using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using static Infin8.Coapp.Utility.MemberVoucherNarration;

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
                    throw new EcsRecoveryException("Delete the existing entry before replacing it.");
                if (addition.Member_Id != master.Member_Id || addition.Created_Date.Date != master.Created_Date.Date
                    || addition.Cash_Or_Adjustment != 2)
                    throw new EcsRecoveryException("Reload the member and check the adjustment date.");
                await StagingDetailsHandler.ApplySocietyBankAsync(work, addition, branch);
                var row = new Staging_Details
                {
                    Staging_Id = stagingId, Member_Id = master.Member_Id, BrCode = branch, Staging_Status = "I",
                    Created_By = master.Created_By, Created_Date = master.Created_Date, Cash_Or_Adjustment = 2,
                    Related_Account_Id = accountId, Ledger_Id = ledgerId, Security_Type = addition.Security_Type,
                    Related_Account_Data = addition.Related_Account_Data,
                    Receipt_Amount = addition.Receipt_Amount, AdjustmentReceipt_Amount = addition.Receipt_Amount,
                    Payment_Amount = addition.Payment_Amount, AdjustmentPayment_Amount = addition.Payment_Amount,
                    Cheque_No = accountId == 11 ? addition.Cheque_No?.Trim() : null,
                    Cheque_Date = accountId == 11 ? addition.Cheque_Date?.Date : null,
                    Issue_Bank_Name = accountId == 11 ? addition.Issue_Bank_Name?.Trim() : null,
                    Narration = StagingDetailsHandler.NarrationText(addition.Narration)
                };
                row.Module_Name = FitVoucherText((await ValidateAdjustmentAsync(row, staged.Settlement, branch)).Name, 50);
                var member = await RequireMemberAsync(master.Member_Id, branch);
                if (ledgerId > 0)
                {
                    row.Related_Account_Data = JsonSerializer.Serialize(new DtoOtherRelatedData
                    {
                        Member_Id = master.Member_Id, Member_No = member.memberno, Member_Name = member.membername,
                        Cheque_No = row.Cheque_No, Cheque_Date = row.Cheque_Date, Issue_Bank_Name = row.Issue_Bank_Name
                    });
                }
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

    private async Task<AdjustmentAccount> ValidateAdjustmentAsync(Staging_Details row, MemberDepositPaymentVM settlement, string branch)
    {
        if (row.Related_Account_Id == EcsLoanRecoveryRepository.RecoveryAccountId)
            throw new EcsRecoveryException(EcsLoanRecoveryHandler.PendingCancellation);

        static bool ValidAmount(double value) => value >= 0 && value < (double)decimal.MaxValue
            && value == (double)Money(value);
        if (!ValidAmount(row.Receipt_Amount) || !ValidAmount(row.Payment_Amount)
            || (row.Receipt_Amount == 0 && row.Payment_Amount == 0)
            || (row.Ledger_Id > 0 && row.Receipt_Amount > 0 && row.Payment_Amount > 0))
            throw new EcsRecoveryException("Enter a positive receipt or payment amount with at most two decimal places.");
        if (row.Cash_Or_Adjustment != 2
            || row.Member_Id != settlement.MemberId || row.Created_Date.Date != settlement.Date)
            throw new EcsRecoveryException("Reload the member and check the adjustment date.");
        if (row.Related_Account_Id == 11 && (string.IsNullOrWhiteSpace(row.Cheque_No) || row.Cheque_No.Length > 50
            || string.IsNullOrWhiteSpace(row.Issue_Bank_Name) || row.Issue_Bank_Name.Length > 100
            || !row.Cheque_Date.HasValue || row.Cheque_Date.Value.Date > settlement.Date))
            throw new EcsRecoveryException("Enter the bank, reference and a date on or before the business day.");
        if (row.Ledger_Id == 0 && string.IsNullOrWhiteSpace(row.Related_Account_Data))
            throw new EcsRecoveryException("The account details are missing. Initiate this entry again.");
        return await Repository.GetAdjustmentAccountAsync(branch, row)
            ?? throw new EcsRecoveryException("Choose an active member account and its applicable branch ledger.");
    }

    private static void CheckTotals(Staging_Details detail, List<Staging_Details> adjustments,
        MemberDepositPaymentVM settlement, string? mode)
    {
        if (adjustments.Any(a => a.Related_Account_Id == EcsLoanRecoveryRepository.RecoveryAccountId))
            throw new EcsRecoveryException(EcsLoanRecoveryHandler.PendingCancellation);
        if (detail.Member_Id != settlement.MemberId || Money(detail.Receipt_Amount) != settlement.Recoverable
            || Money(detail.Payment_Amount) != settlement.Payable)
            throw new EcsRecoveryException("The staged settlement amounts changed. Initiate the cancellation again.");
        if (mode != MemberDepositPaymentVM.AdjustmentMode || settlement.Net <= 0)
        {
            if (adjustments.Count != 0) throw new EcsRecoveryException("This settlement cannot include other accounts.");
            return;
        }
        if (settlement.Recoverable + adjustments.Sum(a => Money(a.Receipt_Amount))
            != settlement.Payable + adjustments.Sum(a => Money(a.Payment_Amount)))
            throw new EcsRecoveryException("Adjustment receipts and payments must tally before submission.");
    }

    private async Task PostProductAdjustmentAsync(Staging_Details row, MemberDepositPaymentVM settlement,
        mem_master holder, Map_General map, decimal user, decimal voucherId, EcsRecoverySavePosting posting,
        EcsRecoveryIdAllocator allocator)
    {
        var transaction = new DtoTransaction
        {
            Staging_Id = row.Staging_Id, Transacted_Member_Id = settlement.MemberId, Transacted_Date = settlement.Date,
            Account_Holder_Member_Id = row.Member_Id, BrCode = holder.brcode, Type = "Member Transaction",
            Related_Account_Id = row.Related_Account_Id, Related_Account_Data = row.Related_Account_Data,
            Security_Type = row.Security_Type, Cash_Or_Adjustment = 2,
            Receipt_Amount = row.Receipt_Amount, AdjustmentReceipt_Amount = row.Receipt_Amount,
            Payment_Amount = row.Payment_Amount, AdjustmentPayment_Amount = row.Payment_Amount,
            Narration = row.Narration
        };
        var entries = await transactions.BuildAccountEntriesAsync([transaction], voucherId, user, settlement.YearId,
            map, new MemberVoucherNarration(holder));
        var ledgers = entries.VoucherTrns.Select(t => t.Led_Id).Distinct().ToArray();
        if (entries.VoucherTrns.Count == 0 || entries.BankRows.Count != 0
            || entries.VoucherTrns.Any(t => t.Voc_Trn_Type != 2 || t.Voc_Id != voucherId || t.BrCode != holder.brcode
                || t.Yr_Id != settlement.YearId || t.Mem_Id != settlement.MemberId || t.Led_Id == map.Cash_Led_Id)
            || !await Repository.AreLedgersActiveAsync(holder.brcode!, ledgers)
            || entries.MemTrns.Any(t => t.Mem_Id != settlement.MemberId || t.BrCode != holder.brcode || t.Trn_Date.Date != settlement.Date)
            || entries.RdTrns.Any(t => t.BrCode != holder.brcode || t.Trn_Date.Date != settlement.Date)
            || entries.LoanTrns.Any(t => t.BrCode != holder.brcode || t.Trn_Date.Date != settlement.Date)
            || entries.VoucherTrns.Sum(t => Money(t.Voc_Rpt)) != Money(row.Receipt_Amount)
            || entries.VoucherTrns.Sum(t => Money(t.Voc_Pmt)) != Money(row.Payment_Amount))
            throw new EcsRecoveryException($"{row.Module_Name} does not match its staged adjustment. Review the account and amounts.");

        // Do not pay a dividend or close a deposit twice when the cancellation has already settled it.
        if (entries.RdTrns.Any(t => settlement.TermDepositIds.Contains(t.TD_Id) || posting.RdTrns.Any(d => d.TD_Id == t.TD_Id))
            || entries.LoanTrns.Any(t => posting.LoanTrns.Any(l => l.Loan_Id == t.Loan_Id))
            || entries.MemTrns.Any(t => posting.MemTrns.Any(m =>
                (t.PbleMaster_Id > 0 && m.PbleMaster_Id == t.PbleMaster_Id) || (t.Acc_Id > 0 && m.Acc_Id == t.Acc_Id))))
            throw new EcsRecoveryException($"{row.Module_Name} includes a balance already settled in this cancellation.");

        await allocator.PrimeSerialsAsync(entries.LoanTrns.Select(t => t.Loan_Id), [], entries.RdTrns.Select(t => t.TD_Id));
        foreach (var t in entries.MemTrns)
        {
            t.Mem_Trn_Id = allocator.NextMemTrnId();
            t.Trn_SlNo = allocator.NextMemTrnSlNo(t.Mem_Id, t.Trn_Type, t.Led_Id);
        }
        foreach (var t in entries.LoanTrns)
        {
            t.Trn_Id = allocator.NextLoanTrnId();
            t.Trn_SlNo = allocator.NextLoanTrnSlNo(t.Loan_Id);
        }
        foreach (var t in entries.RdTrns)
        {
            t.TDTrn_Id = allocator.NextRdTrnId();
            t.Trn_SlNo = allocator.NextRdTrnSlNo(t.TD_Id);
        }
        posting.MemTrns.AddRange(entries.MemTrns);
        posting.LoanTrns.AddRange(entries.LoanTrns);
        posting.RdTrns.AddRange(entries.RdTrns);
        posting.VoucherTrns.AddRange(entries.VoucherTrns);
    }

    private static void PostLedgerAdjustment(Staging_Details row, AdjustmentAccount account, MemberDepositPaymentVM settlement, string branch,
        decimal user, decimal voucherId, EcsRecoverySavePosting posting, EcsRecoveryIdAllocator allocator,
        MemberVoucherNarration particulars)
    {
        posting.VoucherTrns.Add(Utility.GetModalObject.GetFinVoucherTrObject(voucherId, row.Ledger_Id,
            row.Receipt_Amount, row.Payment_Amount, 2, particulars.Format(row.Cheque_No, row.Narration),
            false, user, settlement.YearId, account.Status, FitVoucherText(row.Module_Name ?? "", VoucherDescriptionLength),
            settlement.MemberId, branch, 0, 0, 0));
        if (account.MemberTransactionType > 0)
        {
            posting.MemTrns.Add(new Mem_Trn
            {
                Mem_Trn_Id = allocator.NextMemTrnId(), Trn_SlNo = allocator.NextMemTrnSlNo(settlement.MemberId, account.MemberTransactionType, row.Ledger_Id),
                Trn_Type = account.MemberTransactionType, Mem_Id = settlement.MemberId, Led_Id = row.Ledger_Id,
                Rpt_Amt = row.Receipt_Amount, Pmt_Amt = row.Payment_Amount,
                Trn_Date = settlement.Date, Voc_Id = voucherId, Status = row.Payment_Amount > 0 ? "P" : "R", Usr_Id = user, Yr_Id = settlement.YearId, BrCode = branch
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
