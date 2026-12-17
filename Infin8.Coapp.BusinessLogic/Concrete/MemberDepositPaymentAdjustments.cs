using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic;

public sealed partial class MemberDepositPaymentHandler
{
    public async Task EditAdjustmentAsync(decimal stagingId, string branch, decimal user, bool admin,
        int accountId, decimal ledgerId, DtoStaging_Details? addition)
    {
        await RequireEcsAsync(branch);
        work.BeginTransaction();
        try
        {
            await Repository.LockAsync(branch);
            var (master, detail, adjustments) = await Repository.GetSettlementAsync(stagingId, branch);
            if (master?.Staging_Status != "I" || detail?.Staging_Status != "I"
                || (master.Created_By != user && !admin))
                throw new EcsRecoveryException("Only the Maker can edit an initiated cancellation.");
            var staged = Read(detail.Related_Account_Data);
            if (staged.Payment.Mode != MemberDepositPaymentVM.AdjustmentMode || staged.Settlement.Net <= 0)
                throw new EcsRecoveryException("Only a positive adjustment settlement can include other accounts.");

            var existing = adjustments.Find(a => a.Related_Account_Id == accountId && a.Ledger_Id == ledgerId);
            if (addition == null)
            {
                if (existing == null) throw new EcsRecoveryException("The adjustment entry was already removed.");
                Repository.RemoveDetail(existing);
            }
            else
            {
                if (existing != null)
                    throw new EcsRecoveryException("This ledger is already included. Delete its entry before replacing it.");
                if (addition.Member_Id != master.Member_Id || addition.Created_Date.Date != master.Created_Date.Date
                    || addition.Cash_Or_Adjustment != 2)
                    throw new EcsRecoveryException("Reload the member and check the adjustment date.");
                var row = new Staging_Details
                {
                    Staging_Id = stagingId, Member_Id = master.Member_Id, BrCode = branch, Staging_Status = "I",
                    Created_By = master.Created_By, Created_Date = master.Created_Date, Cash_Or_Adjustment = 2,
                    Related_Account_Id = accountId, Ledger_Id = ledgerId,
                    Receipt_Amount = addition.Receipt_Amount, AdjustmentReceipt_Amount = addition.Receipt_Amount,
                    Payment_Amount = addition.Payment_Amount, AdjustmentPayment_Amount = addition.Payment_Amount,
                    Cheque_No = accountId == 11 ? addition.Cheque_No?.Trim() : null,
                    Cheque_Date = accountId == 11 ? addition.Cheque_Date?.Date : null,
                    Issue_Bank_Name = accountId == 11 ? addition.Issue_Bank_Name?.Trim() : null
                };
                row.Module_Name = FitVoucherText(await ValidateAdjustmentAsync(row, staged.Settlement, branch), 50);
                var member = await RequireMemberAsync(master.Member_Id, branch);
                row.Related_Account_Data = JsonSerializer.Serialize(new DtoOtherRelatedData
                {
                    Member_Id = master.Member_Id, Member_No = member.memberno, Member_Name = member.membername,
                    Cheque_No = row.Cheque_No, Cheque_Date = row.Cheque_Date, Issue_Bank_Name = row.Issue_Bank_Name
                });
                await Repository.AddDetailsAsync(row);
            }
            await work.CompleteAsync();
            work.CommitTransaction();
        }
        catch
        {
            work.RollBack();
            throw;
        }
    }

    private async Task<string> ValidateAdjustmentAsync(Staging_Details row, MemberDepositPaymentVM settlement, string branch)
    {
        static bool ValidAmount(double value) => value >= 0 && value < (double)decimal.MaxValue
            && value == (double)Money(value);
        if (!ValidAmount(row.Receipt_Amount) || !ValidAmount(row.Payment_Amount)
            || (row.Receipt_Amount > 0) == (row.Payment_Amount > 0))
            throw new EcsRecoveryException("Enter a positive receipt or payment amount with at most two decimal places.");
        if (row.Cash_Or_Adjustment != 2 || !MemberDepositPaymentVM.CanAdjust(row.Related_Account_Id, row.Receipt_Amount > 0)
            || row.Member_Id != settlement.MemberId || row.Created_Date.Date != settlement.Date)
            throw new EcsRecoveryException("Choose a bank ledger, a general ledger or a member suspense creditor receipt for this adjustment.");
        if (row.Related_Account_Id == 11 && (string.IsNullOrWhiteSpace(row.Cheque_No) || row.Cheque_No.Length > 50
            || string.IsNullOrWhiteSpace(row.Issue_Bank_Name) || row.Issue_Bank_Name.Length > 100
            || !row.Cheque_Date.HasValue || row.Cheque_Date.Value.Date > settlement.Date))
            throw new EcsRecoveryException("Enter the bank, reference and a date on or before the business day.");
        if (row.Related_Account_Id == 21 && settlement.Lines.Any(l => l.LedgerId == row.Ledger_Id))
            throw new EcsRecoveryException("This ledger is already included in the settlement.");
        return await Repository.AdjustmentLedgerAsync(branch, row.Related_Account_Id, row.Ledger_Id)
            ?? throw new EcsRecoveryException("Select an active branch ledger for this account. Use Member Suspense Creditor for suspense credits.");
    }

    private async Task CheckTotalsAsync(Staging_Details detail, List<Staging_Details> adjustments,
        MemberDepositPaymentVM settlement, string? mode, string branch)
    {
        if (detail.Member_Id != settlement.MemberId || Money(detail.Receipt_Amount) != settlement.Recoverable
            || Money(detail.Payment_Amount) != settlement.Payable)
            throw new EcsRecoveryException("The staged settlement amounts changed. Initiate the cancellation again.");
        if (mode != MemberDepositPaymentVM.AdjustmentMode || settlement.Net <= 0)
        {
            if (adjustments.Count != 0) throw new EcsRecoveryException("This settlement cannot include other accounts.");
            return;
        }
        foreach (var row in adjustments)
            await ValidateAdjustmentAsync(row, settlement, branch);
        if (settlement.Recoverable + adjustments.Sum(a => Money(a.Receipt_Amount))
            != settlement.Payable + adjustments.Sum(a => Money(a.Payment_Amount)))
            throw new EcsRecoveryException("Adjustment receipts and payments must tally before submission.");
    }

    private static void PostAdjustment(Staging_Details row, MemberDepositPaymentVM settlement, string branch,
        decimal user, decimal voucherId, EcsRecoverySavePosting posting, EcsRecoveryIdAllocator allocator)
    {
        var status = row.Related_Account_Id switch { 3 => "GB", 11 => "Q", 21 => "G", _ => throw new InvalidOperationException() };
        posting.VoucherTrns.Add(Utility.GetModalObject.GetFinVoucherTrObject(voucherId, row.Ledger_Id,
            row.Receipt_Amount, row.Payment_Amount, 2, FitVoucherText(settlement.Member, VoucherLineNarrationLength),
            false, user, settlement.YearId, status, FitVoucherText(row.Module_Name ?? "", VoucherDescriptionLength),
            settlement.MemberId, branch, 0, 0, 0));
        if (row.Related_Account_Id == 3)
        {
            posting.MemTrns.Add(new Mem_Trn
            {
                Mem_Trn_Id = allocator.NextMemTrnId(), Trn_SlNo = allocator.NextMemTrnSlNo(settlement.MemberId, 2, row.Ledger_Id),
                Trn_Type = 2, Mem_Id = settlement.MemberId, Led_Id = row.Ledger_Id, Rpt_Amt = row.Receipt_Amount,
                Trn_Date = settlement.Date, Voc_Id = voucherId, Status = "R", Usr_Id = user, Yr_Id = settlement.YearId, BrCode = branch
            });
        }
        if (row.Related_Account_Id == 11)
        {
            var entry = Utility.GetModalObject.GetFinVocBankObject(settlement.Date, settlement.MemberId,
                row.Receipt_Amount > 0 ? "C" : "O", row.Issue_Bank_Name!, voucherId, row.Ledger_Id,
                row.Receipt_Amount + row.Payment_Amount, row.Cheque_No!, row.Cheque_Date, null, 0, false, null,
                "", null, 0, user, settlement.YearId, false, branch);
            entry.Fvb_Id = allocator.NextFvbId();
            posting.BankRows.Add(entry);
        }
    }
}
