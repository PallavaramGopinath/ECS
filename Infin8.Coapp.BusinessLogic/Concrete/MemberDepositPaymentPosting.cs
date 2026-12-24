using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Utility;
using static Infin8.Coapp.Utility.MemberVoucherNarration;

namespace Infin8.Coapp.BusinessLogic;

public sealed partial class MemberDepositPaymentHandler
{
    private const int VoucherDescriptionLength = 25;
    private const int VoucherNarrationLength = 255;

    public Task<bool> IsSettlementAsync(decimal stagingId, string branch) => Repository.IsSettlementAsync(stagingId, branch);

    public async Task<MemberDepositPaymentStaging?> GetStagedAsync(decimal stagingId, string branch)
    {
        var (master, detail, _) = await Repository.GetSettlementAsync(stagingId, branch);
        if (master != null && detail != null)
            return Read(detail.Related_Account_Data) with { VoucherId = master.Staging_Status == "V" ? master.Voc_Id : null };

        var archived = await Repository.GetArchivedSettlementAsync(stagingId, branch);
        return archived == null ? null : Read(archived.Data) with { VoucherId = archived.VoucherId };
    }

    public Task<List<MemberDepositPaymentHistoryItem>> GetHistoryAsync(string branch, DateTime date) =>
        Repository.GetHistoryAsync(branch, date);

    public async Task<decimal> StageAsync(decimal memberId, MemberDepositPaymentRequest request, string branch, decimal user)
    {
        await RequireEcsAsync(branch);
        work.BeginTransaction();
        try
        {
            await Repository.LockAsync(branch);
            var member = await RequireMemberAsync(memberId, branch);
            var day = await GetDayAsync(branch, allowDraft: request.Mode == MemberDepositPaymentVM.AdjustmentMode);
            var map = await work.MapGeneral.GetMapGeneralAsync(branch);
            var current = await CalculateAsync(member, day, map, 0);
            var payment = Validate(current, request);
            var stage = new MemberDepositPaymentStaging(current, payment);
            var master = new Staging_Master
            {
                Member_Id = memberId, Created_By = user, Created_Date = current.Date, Staging_Status = "I",
                BrCode = branch, Type = "Member Transaction", Session_Id = ""
            };
            var stagingId = await work.StagingMaster.AddStagingMaster(master);
            await Repository.AddDetailsAsync(new Staging_Details
            {
                Staging_Id = stagingId, Member_Id = memberId, BrCode = branch, Staging_Status = "I",
                Related_Account_Id = MemberDepositPaymentVM.AccountId, Module_Name = "Member Transaction",
                Created_By = user, Created_Date = current.Date, Cash_Or_Adjustment = payment.Mode == "cash" ? 1 : 2,
                Receipt_Amount = (double)current.Recoverable, Payment_Amount = (double)current.Payable,
                CashPayment_Amount = payment.Mode == "cash" ? (double)current.Net : 0,
                AdjustmentReceipt_Amount = (double)current.Recoverable,
                AdjustmentPayment_Amount = (double)(payment.Mode == "cash" ? current.Recoverable : current.Payable),
                Related_Account_Data = JsonSerializer.Serialize(stage)
            });
            await work.CompleteAsync();
            work.CommitTransaction();
            return stagingId;
        }
        catch
        {
            work.RollBack();
            throw;
        }
    }

    public async Task<bool> MoveAsync(decimal stagingId, string branch, decimal user, bool admin, string from, string to)
    {
        work.BeginTransaction();
        try
        {
            await Repository.LockAsync(branch);
            var (master, detail, adjustments) = await Repository.GetSettlementAsync(stagingId, branch);
            if (master?.Staging_Status != from || detail?.Staging_Status != from || adjustments.Any(a => a.Staging_Status != from))
                throw new EcsRecoveryException("The cancellation is no longer at this stage.");
            if (from == "I" && master.Created_By != user && !admin)
                throw new EcsRecoveryException("Only the Maker who initiated the cancellation can submit or remove it.");
            if (from == "M" && master.Created_By == user && !admin)
                throw new EcsRecoveryException("A different Checker must review the cancellation.");
            if (to == "M")
            {
                var staged = Read(detail.Related_Account_Data);
                CheckTotals(detail, adjustments, staged.Settlement, staged.Payment.Mode);
            }
            master.Staging_Status = detail.Staging_Status = to;
            foreach (var row in adjustments) row.Staging_Status = to;
            if (to == "R")
            {
                master.Checked_By = detail.Checked_By = user;
                master.Checked_Date = detail.Checked_Date = (await Repository.GetBusinessDayAsync(branch))?.Calendar_Date;
                foreach (var row in adjustments)
                {
                    row.Checked_By = user;
                    row.Checked_Date = master.Checked_Date;
                }
            }
            await work.CompleteAsync();
            work.CommitTransaction();
            return true;
        }
        catch
        {
            work.RollBack();
            throw;
        }
    }

    public async Task<DtoVoucher> ApproveAsync(decimal stagingId, string branch, decimal checker, bool admin)
    {
        await RequireEcsAsync(branch);
        work.BeginTransaction();
        try
        {
            await work.EcsRecovery.LockRecoveryWritesAsync(branch);
            await Repository.LockAsync(branch);
            var (master, detail, adjustments) = await Repository.GetSettlementAsync(stagingId, branch);
            if (master?.Staging_Status != "M" || detail?.Staging_Status != "M" || master.Member_Id != detail.Member_Id
                || adjustments.Any(a => a.Staging_Status != "M"))
                throw new EcsRecoveryException("The cancellation is no longer pending approval.");
            if (!admin && master.Created_By == checker)
                throw new EcsRecoveryException("A different Checker must approve the cancellation.");

            var staged = Read(detail.Related_Account_Data);
            var member = await RequireMemberAsync(master.Member_Id, branch, update: true);
            var day = await GetDayAsync(branch);
            var map = await work.MapGeneral.GetMapGeneralAsync(branch);
            var settlement = await CalculateAsync(member, day, map, stagingId);
            if (master.Created_Date.Date != settlement.Date || staged.Settlement.YearId != settlement.YearId)
                throw new EcsRecoveryException("The business day has changed. Reject the cancellation and initiate it again.");
            var payment = Validate(settlement, staged.Payment);
            CheckTotals(detail, adjustments, settlement, payment.Mode);
            var result = await PostAsync(settlement, payment, branch, checker, map, member, adjustments, stagingId);
            member.memberstatus = 2;
            master.Staging_Status = detail.Staging_Status = "V";
            master.Checked_By = detail.Checked_By = checker;
            master.Checked_Date = detail.Checked_Date = settlement.Date;
            if (result.Voc_Id > 0) master.Voc_Id = detail.Voc_Id = result.Voc_Id;
            foreach (var row in adjustments)
            {
                row.Staging_Status = "V";
                row.Checked_By = checker;
                row.Checked_Date = settlement.Date;
                row.Voc_Id = result.Voc_Id;
            }
            await work.CompleteAsync();
            work.CommitTransaction();
            return result;
        }
        catch
        {
            work.RollBack();
            throw;
        }
    }

    private static MemberDepositPaymentStaging Read(string? data)
    {
        try
        {
            return JsonSerializer.Deserialize<MemberDepositPaymentStaging>(data ?? "")
                ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new EcsRecoveryException("The staged cancellation data is invalid. Reject the transaction and initiate it again.");
        }
    }

    private static MemberDepositPaymentRequest Validate(MemberDepositPaymentVM current, MemberDepositPaymentRequest request)
    {
        if (current.Blockers.Count > 0) throw new EcsRecoveryException(string.Join(" ", current.Blockers));
        if (current.Net < 0)
            throw new EcsRecoveryException($"Collect and post the ₹{-current.Net:N2} shortfall before cancellation.");
        if (current.Revision != request.Revision)
            throw new EcsRecoveryException("The business date, balances or account mappings changed. Refresh or re-initiate the cancellation.");
        if (current.Net == 0)
            return request with { Mode = null, BankId = 0, Reference = null, ReferenceDate = null };
        if (request.Mode == MemberDepositPaymentVM.AdjustmentMode)
            return request with { BankId = 0, Reference = null, ReferenceDate = null };
        if (request.Mode == "cash" && current.CashAvailable)
            return request with { BankId = 0, Reference = null, ReferenceDate = null };
        if (request.Mode == "bank" && current.Banks.Any(b => b.Id == request.BankId)
            && request.Reference?.Trim().Length is > 0 and <= 50 && request.ReferenceDate.HasValue
            && request.ReferenceDate.Value.Date <= current.Date)
            return request with { Reference = request.Reference.Trim(), ReferenceDate = request.ReferenceDate.Value.Date };
        throw new EcsRecoveryException("Select a valid payout mode. A bank payout requires a reference and a date on or before the business day.");
    }

    private async Task<DtoVoucher> PostAsync(MemberDepositPaymentVM settlement, MemberDepositPaymentRequest payment,
        string branch, decimal user, Map_General map, mem_master holder, List<Staging_Details> adjustments, decimal stagingId)
    {
        var date = settlement.Date;
        var year = settlement.YearId;
        var member = settlement.MemberId;
        var result = new DtoVoucher { IsCheckerApproved = true, Voc_Date = date, brCode = branch, Voc_Type = 5 };
        var loans = await Repository.GetLoanAccountsAsync(member, branch, date);
        var savings = await Repository.GetSavingsAccountsAsync(member, branch);
        foreach (var account in savings.Where(a => a.Acc_Status != 2)) account.Acc_Status = 2;
        foreach (var loan in loans)
        {
            loan.IsAccountClosed = true;
            loan.AccountClosedDate = date;
        }
        if (settlement.TermDepositIds.Count > 0)
            await work.EcsRdRefund.MarkClosedAsync(settlement.TermDepositIds, branch);
        if (settlement.Payable == 0 && settlement.Recoverable == 0)
        {
            if (settlement.Lines.Count > 0)
                throw new EcsRecoveryException("Reconcile the remaining term deposit interest before cancelling a zero-balance member.");
            return result;
        }

        var particulars = new MemberVoucherNarration(holder);
        var narration = FitVoucherText($"Member cancellation · {settlement.Member}", VoucherNarrationLength);
        var (receiptNumber, paymentNumber) = await work.EcsLoanDisbursement.GetNextVoucherSlNosAsync(year, branch);
        var allocator = await work.EcsRecovery.CreateIdAllocatorAsync(branch);
        await allocator.PrimeSerialsAsync(loans.Select(loan => loan.Loan_Id), [member], settlement.TermDepositIds);
        var voucherId = allocator.NextVocId();
        var hasReceipt = settlement.Recoverable > 0 || adjustments.Any(a => a.Receipt_Amount > 0);
        var totalPayment = settlement.Payable + adjustments.Sum(a => Money(a.Payment_Amount));
        var header = GetModalObject.GetFinVoucherObject(voucherId, "", 0, date, 5, "MTRN", (double)totalPayment, true,
            hasReceipt ? receiptNumber : 0, hasReceipt ? $"AR/{receiptNumber}" : null, hasReceipt ? "AR" : null,
            paymentNumber, $"VR/{paymentNumber}", "VR", user, year, branch, member, narration);
        var posting = new EcsRecoverySavePosting { Voucher = header };
        var voucherLines = posting.VoucherTrns;
        var adjustmentPaymentsRemaining = payment.Mode == "cash" ? settlement.Recoverable : settlement.Payable;
        foreach (var line in settlement.Lines)
        {
            double credit = line.Recoverable ? (double)line.Amount : 0;
            double debit = line.Recoverable ? 0 : (double)line.Amount;
            var adjustmentDebit = Math.Min(Money(debit), adjustmentPaymentsRemaining);
            var cashDebit = Money(debit) - adjustmentDebit;
            adjustmentPaymentsRemaining -= adjustmentDebit;
            // The Day Book already groups rows by ledger. Keep account and period references.
            var lineNarration = line.Kind switch
            {
                MemberSettlementKind.ShareCapital or MemberSettlementKind.Creditor or MemberSettlementKind.Debtor
                    or MemberSettlementKind.Deposit or MemberSettlementKind.DepositInterest
                    or MemberSettlementKind.DepositPenal or MemberSettlementKind.WelfareAllocation
                    or MemberSettlementKind.WelfareShareReceived or MemberSettlementKind.WelfareSharePaid => particulars.Format(),
                _ => particulars.Format(line.Particulars)
            };
            var description = line.Kind == MemberSettlementKind.Dividend
                ? "Approved dividend"
                : FitVoucherText(line.Particulars, VoucherDescriptionLength);
            if (credit > 0 || adjustmentDebit > 0)
                voucherLines.Add(GetModalObject.GetFinVoucherTrObject(voucherId, line.LedgerId, credit, (double)adjustmentDebit, 2,
                    lineNarration, false, user, year, "DP", description, member, branch, line.AccountId, 0, 0));
            if (cashDebit > 0)
                voucherLines.Add(GetModalObject.GetFinVoucherTrObject(voucherId, line.LedgerId, 0, (double)cashDebit, 1,
                    lineNarration, false, user, year, "DP", description, member, branch, line.AccountId, 0, 0));
            if (line.Kind is MemberSettlementKind.ShareCapital or MemberSettlementKind.Creditor or MemberSettlementKind.Debtor
                or MemberSettlementKind.Dividend or MemberSettlementKind.Savings or MemberSettlementKind.SavingsInterest)
            {
                var row = new Mem_Trn { Mem_Id = member, Led_Id = line.LedgerId, Trn_Date = date, Voc_Id = voucherId,
                    Usr_Id = user, Yr_Id = year, BrCode = branch, Status = "P" };
                switch (line.Kind)
                {
                    case MemberSettlementKind.ShareCapital: row.Trn_Type = 3; row.Pmt_Amt = debit; break;
                    case MemberSettlementKind.Creditor: row.Trn_Type = 2; row.Pmt_Amt = debit; break;
                    case MemberSettlementKind.Debtor: row.Trn_Type = 1; row.Rpt_Amt = credit; row.Status = "R"; break;
                    case MemberSettlementKind.Dividend:
                        row.Trn_Type = 3;
                        row.Led_Id = line.SubledgerId;
                        row.PbleMaster_Id = line.PeriodId;
                        row.IntPaid_Amt = debit;
                        break;
                    case MemberSettlementKind.Savings: row.Trn_Type = 7; row.Acc_Id = line.AccountId; row.Pmt_Amt = debit; break;
                    case MemberSettlementKind.SavingsInterest:
                        row.Trn_Type = 7;
                        row.Acc_Id = line.AccountId;
                        row.IntPaid_Amt = debit;
                        row.IntCalc_Amt = (double)line.Fresh;
                        row.IntCalc_Date = date;
                        break;
                }
                row.Mem_Trn_Id = allocator.NextMemTrnId();
                row.Trn_SlNo = allocator.NextMemTrnSlNo(member, row.Trn_Type, row.Led_Id);
                posting.MemTrns.Add(row);
            }
            // One deposit row records both sides of the member's family welfare interest share.
            if (line.Kind is MemberSettlementKind.Deposit or MemberSettlementKind.DepositInterest or MemberSettlementKind.DepositPenal
                or MemberSettlementKind.WelfareShareReceived)
            {
                var depositId = (int)line.AccountId;
                var welfareShare = line.Kind == MemberSettlementKind.WelfareShareReceived ? credit : 0;
                posting.DepositTrns.Add(new Deposit_Trn
                {
                    Trn_Id = allocator.NextDepositTrnId(), Trn_SlNo = allocator.NextDepositTrnSlNo(member, depositId),
                    Deposit_Id = depositId, Mem_Id = member, Trn_Date = date, Is_Active = true,
                    Voc_Id = voucherId, Usr_Id = user, Yr_Id = year, BrCode = branch,
                    Pble_Master_Id = (int)line.PeriodId,
                    Status = line.Kind == MemberSettlementKind.DepositInterest ? "I"
                        : line.Kind == MemberSettlementKind.DepositPenal ? "R" : "P",
                    Receipt_Amount = welfareShare,
                    Paid_Amount = line.Kind == MemberSettlementKind.Deposit ? debit : welfareShare,
                    Interest_Calculated_Amount = line.Kind == MemberSettlementKind.DepositInterest ? (double)line.Fresh : 0,
                    Interest_Calculated_Date = line.Kind == MemberSettlementKind.DepositInterest && line.Fresh > 0 ? date : null,
                    Interest_Paid_Amount = line.Kind == MemberSettlementKind.DepositInterest ? debit : 0,
                    Penal_Interest_Received_Amount = line.Kind == MemberSettlementKind.DepositPenal ? credit : 0
                });
            }
        }

        foreach (var group in settlement.LoanRecoveries().GroupBy(l => l.AccountId))
        {
            var loan = loans.Single(l => l.Loan_Id == group.Key);
            var principal = group.SingleOrDefault(l => l.Kind == MemberSettlementKind.LoanPrincipal);
            var interest = group.SingleOrDefault(l => l.Kind == MemberSettlementKind.LoanInterest);
            var penal = group.SingleOrDefault(l => l.Kind == MemberSettlementKind.LoanPenal);
            loan.LastIntApplication_Date = date;
            if (penal != null) loan.LastPIApplication_Date = date;
            posting.LoanTrns.Add(new Loan_Trn
            {
                Trn_Id = allocator.NextLoanTrnId(), Trn_SlNo = allocator.NextLoanTrnSlNo(loan.Loan_Id),
                Loan_Id = loan.Loan_Id, Demand_Id = allocator.ZeroId, Trn_Status = "R", Trn_Date = date,
                PrlColl_Amt = (double)(principal?.Amount ?? 0), IntCalc_Amt = (double)(interest?.Fresh ?? 0),
                IntCalc_Date = date, IntColl_Amt = (double)(interest?.Amount ?? 0),
                PICalc_Amt = (double)(penal?.Fresh ?? 0), PIColl_Amt = (double)(penal?.Amount ?? 0),
                PICalc_Date = penal != null ? date : null, Soc_Roi = loan.Roi, SocPI_Rate = loan.Pi,
                Voc_Id = voucherId, Usr_Id = user, Yr_Id = year, BrCode = branch, Voc_Status = "V"
            });
        }

        foreach (var row in adjustments)
        {
            var account = await ValidateAdjustmentAsync(row, settlement, branch);
            if (row.Ledger_Id > 0)
                PostLedgerAdjustment(row, account, settlement, branch, user, voucherId, posting, allocator, particulars);
            else
                await PostProductAdjustmentAsync(row, settlement, holder, map, user, voucherId, posting, allocator);
        }

        if (settlement.Net > 0 && payment.Mode != MemberDepositPaymentVM.AdjustmentMode)
        {
            var bank = payment.Mode == "bank" ? settlement.Banks.Single(b => b.Id == payment.BankId) : null;
            var ledger = bank?.Id ?? map.Cash_Led_Id;
            var mode = bank == null ? 1 : 2;
            var net = (double)settlement.Net;
            // Cash control rows store the physical movement. A bank payout uses the ledger credit column.
            voucherLines.Add(GetModalObject.GetFinVoucherTrObject(voucherId, ledger, bank == null ? 0 : net, bank == null ? net : 0, mode,
                particulars.Format(payment.Reference), false, user, year,
                MemberDepositPaymentVM.SettlementLedgerStatus,
                FitVoucherText(payment.Reference ?? "", VoucherDescriptionLength), member, branch, 0, 0, 0));
            if (bank != null)
            {
                var entry = GetModalObject.GetFinVocBankObject(date, member, "O", bank.Name, voucherId, ledger,
                    (double)settlement.Net, payment.Reference!, payment.ReferenceDate, null, 0, false, null, "", null, 0,
                    user, year, false, branch);
                entry.Fvb_Id = allocator.NextFvbId();
                posting.BankRows.Add(entry);
            }
        }

        var cashPayment = payment.Mode == "cash" ? settlement.Net : 0;
        if (voucherLines.Sum(l => Money(l.Voc_Rpt)) + cashPayment != totalPayment ||
            voucherLines.Sum(l => Money(l.Voc_Pmt)) - cashPayment != totalPayment)
            throw new InvalidOperationException("The member cancellation voucher is out of balance.");

        var terms = BuildTermDepositRows(settlement, voucherId, user, branch);
        var links = new EcsDepositSettlementEvents(work);
        await links.PrepareAsync(branch,stagingId,terms);
        await links.PrepareMemberAsync(branch,member,date,posting.DepositTrns,allocator);
        foreach (var row in terms)
        {
            row.TDTrn_Id = allocator.NextRdTrnId();
            row.Trn_SlNo = allocator.NextRdTrnSlNo(row.TD_Id);
            posting.RdTrns.Add(row);
        }
        foreach (var line in voucherLines) line.Voc_Trn_Id = allocator.NextVocTrnId();
        await work.EcsRecovery.AddSaveAsync(posting);
        await links.SaveAsync();
        result.Voc_Id = voucherId;
        result.Voc_Rpt_No = header.Voc_Rpt_No;
        result.Voc_Pmt_No = header.Voc_Pmt_No;
        return result;
    }
}
