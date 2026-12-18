using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using System.Text.Json;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>Locker Closure, acc 57 (specs/lockers/02-locker-closure.md). The rules are in <see cref="LockerClosureCalculator"/>.</summary>
    public class LockerClosuresHandler : ILockerClosuresHandler
    {
        public const int RemarksMaxLength = 500;

        readonly IUnitOfWork _unitOfWork;
        public LockerClosuresHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<List<LockerClosureBalanceDto>> GetClosureBalancesAsync(decimal memId, DateTime closureDate, string brCode,
            decimal excludeStagingId = 0) =>
            (await LoadAsync(memId, closureDate, brCode, excludeStagingId)).Lines;

        async Task<(List<LockerClosureBalanceDto> Lines, Dictionary<decimal, LockerClosureDeposit> Deposits)> LoadAsync(
            decimal memId, DateTime closureDate, string brCode, decimal excludeStagingId)
        {
            var repo = _unitOfWork.LockerClosures;
            var lines = await repo.GetActiveAllotmentsAsync(memId, brCode);
            if (lines.Count == 0) return (lines, new());

            var deposits = await repo.GetDepositsAsync(lines.Select(x => x.DepositId), brCode);
            // §6 locks: a pending closure of the allotment (other than the line being approved), or any pending rent receipt.
            var pendingClosures = await PendingAllotmentIdsAsync(LockerStatuses.ClosureAccountId, brCode, excludeStagingId,
                json => JsonbObject.ConvertFromJsonForLockerClosure(json)?.AllotmentId);
            var pendingRents = await PendingAllotmentIdsAsync(LockerStatuses.RentReceiptAccountId, brCode, 0,
                json => JsonbObject.ConvertFromJsonForLockerRentReceipt(json)?.AllotmentId);

            bool? oneClosedRule = null;   // read once, only when a line gets that far
            foreach (var line in lines)
            {
                line.ClosureDate = closureDate.Date;
                string? block = null;
                if (line.DepositId != 0)
                {
                    if (!deposits.TryGetValue(line.DepositId, out var dep))
                        block = $"Locker {line.LockerNumber}: its deposit (TD id {line.DepositId}) is not found in this branch";
                    else
                    {
                        line.DepositNo = dep.TdNo;
                        line.DepositDate = dep.ValueDate;
                        line.InterestRate = dep.Roi;
                        line.DepositReceived = dep.Received;
                        line.DepositPaid = dep.Paid;
                        line.InterestCalculatedBefore = dep.InterestCalculated;
                        line.InterestPaidBefore = dep.InterestPaid;
                        block = dep.Deleted ? $"Locker {line.LockerNumber}: its deposit is deleted"
                              : dep.Closed ? $"Locker {line.LockerNumber}: its deposit is already closed"
                              : dep.Lien ? $"Locker {line.LockerNumber}: its deposit is under lien for a loan"
                              : dep.MemId != memId ? $"Locker {line.LockerNumber}: its deposit belongs to another member"
                              : dep.Received - dep.Paid < -LockerClosureCalculator.Tolerance
                                  ? $"Locker {line.LockerNumber}: more deposit has been paid than received"
                              : null;
                    }
                }
                LockerClosureCalculator.Compute(line);

                block ??= closureDate.Date < line.AllotmentDate.Date
                        ? $"Locker {line.LockerNumber} was allotted on {line.AllotmentDate:dd-MM-yyyy}, after the closure date"
                    : pendingClosures.Contains(line.AllotmentId)
                        ? $"Locker {line.LockerNumber} is already in a closure awaiting approval"
                    : pendingRents.Contains(line.AllotmentId)
                        ? $"Locker {line.LockerNumber} has a rent receipt awaiting approval"
                    : null;
                // Until 04-locker-reclosure.sql drops the unique key (customer_id, locker_id, status), the database keeps
                // only one Closed row per member and locker, so a second closure would fail at save (spec 02 §9.3).
                if (block == null && (oneClosedRule ??= await repo.OneClosedAllotmentRuleAppliesAsync())
                    && await repo.HasClosedAllotmentAsync(memId, line.LockerId, brCode))
                    block = $"Member has closed locker {line.LockerNumber} before, and this database keeps only one closed allotment " +
                            "per member and locker until specs/lockers/04-locker-reclosure.sql is run";
                line.Block = block;
            }
            return (lines, deposits);
        }

        async Task<HashSet<decimal>> PendingAllotmentIdsAsync(int accId, string brCode, decimal excludeStagingId,
            Func<string, decimal?> allotmentOf)
        {
            var ids = new HashSet<decimal>();
            foreach (var line in await _unitOfWork.LockerClosures.GetPendingLinesAsync(accId, brCode))
            {
                if (line.StagingId == excludeStagingId) continue;
                try
                {
                    var id = allotmentOf(line.Data);
                    if (id is > 0) ids.Add(id.Value);
                }
                catch (JsonException ex)
                {
                    Console.WriteLine($"Locker closure: unreadable pending acc {accId} line of staging {line.StagingId} skipped. {ex.Message}");
                }
            }
            return ids;
        }

        public async Task<LockerClosurePosting> BuildPostingAsync(LockerClosureDto staged, decimal stagingId, DateTime stagingDate,
            decimal lineMemberId, double lineReceipt, double linePayment, int trnType,
            string brCode, decimal yrId, decimal usrId, decimal vocId, string status)
        {
            var repo = _unitOfWork.LockerClosures;
            var date = staged.TransactionDate.Date;
            string lockerNo = staged.LockerNumber?.Trim() ?? "";

            // --- context (§5.1) ---
            if (staged.AllotmentId == 0 || staged.CustomerId == 0)
                throw new EcsRecoveryException("Locker closure data is incomplete. Reject it and re-initiate.");
            if (staged.CustomerId != lineMemberId)
                throw new EcsRecoveryException($"Locker {lockerNo}: the closure is for another member than its transaction line. Reject it and re-initiate.");
            if (date != stagingDate.Date)
                throw new EcsRecoveryException(
                    $"Locker {lockerNo}: closure dated {date:dd-MM-yyyy} does not match its voucher date {stagingDate:dd-MM-yyyy}. Reject it and re-initiate.");

            // --- recompute and compare (§5.1) ---
            var (lines, deposits) = await LoadAsync(staged.CustomerId, date, brCode, stagingId);
            var fresh = lines.FirstOrDefault(l => l.AllotmentId == staged.AllotmentId)
                ?? throw new EcsRecoveryException($"Locker {lockerNo} is no longer allotted to this member. Reject the closure.");
            lockerNo = fresh.LockerNumber?.Trim() ?? lockerNo;
            if (fresh.Block != null)
                throw new EcsRecoveryException(fresh.Block + ". Reject the closure.");
            var changed = LockerClosureCalculator.Changed(staged, fresh);
            if (changed != null)
                throw new EcsRecoveryException($"Locker {lockerNo}: {changed} has changed since this closure was initiated. Reject it and re-initiate.");
            var (receipt, payment) = LockerClosureCalculator.LineAmounts(fresh.NetAmount);
            if (!LockerClosureCalculator.Near(lineReceipt, receipt) || !LockerClosureCalculator.Near(linePayment, payment))
                throw new EcsRecoveryException(
                    $"Locker {lockerNo}: the transaction line (receipt ₹{lineReceipt:N2}, payment ₹{linePayment:N2}) does not match the closure's net ₹{fresh.NetAmount:N2}. Reject it and re-initiate.");

            // --- ledgers (§5.3) ---
            decimal depositLed = 0, interestLed = 0, rentLed = 0;
            if (fresh.DepositId != 0 && (fresh.DepositRefundAmount > 0 || fresh.InterestPayable > 0))
            {
                var dep = deposits[fresh.DepositId];
                var ledgers = await repo.GetSchemeLedgersAsync(dep.SchemeId)
                    ?? throw new EcsRecoveryException($"Locker {lockerNo}: the deposit's scheme {dep.SchemeId} is missing. Set it up first.");
                depositLed = ledgers.LedId;
                interestLed = ledgers.IntLedId;
                if (fresh.DepositRefundAmount > 0 && depositLed == 0)
                    throw new EcsRecoveryException($"Locker {lockerNo}: the deposit's scheme has no deposit ledger. Set it on the scheme first.");
                if (fresh.InterestPayable > 0 && interestLed == 0)
                    throw new EcsRecoveryException($"Locker {lockerNo}: the deposit's scheme has no interest ledger. Set it on the scheme first.");
            }
            if (fresh.RentDue > 0)
            {
                var settings = await _unitOfWork.LockerSettings.GetLockerSetting(brCode);
                rentLed = settings?.Rent_Ledger_Id ?? 0;
                if (rentLed == 0)
                    throw new EcsRecoveryException("Locker settings have no rent ledger for this branch. Set it up first.");
            }

            // --- voucher lines (§5.3) ---
            var posting = new LockerClosurePosting();
            string member = $"{staged.CustomerNo?.Trim()} {staged.CustomerName?.Trim()}".Trim();
            string desc = "Locker " + lockerNo;
            string narration = $"{member} Locker Closure Locker No {lockerNo}".Trim();
            foreach (var l in LockerClosureCalculator.Lines(fresh.DepositRefundAmount, fresh.InterestPayable, fresh.RentDue, trnType))
            {
                decimal led = l.Head switch
                {
                    LockerClosureCalculator.Head.Deposit => depositLed,
                    LockerClosureCalculator.Head.Interest => interestLed,
                    _ => rentLed
                };
                posting.VoucherTrns.Add(GetModalObject.GetFinVoucherTrObject(vocId, led, l.Receipt, l.Payment, l.TrnType, narration,
                    false, usrId, yrId, status, desc, staged.CustomerId, brCode, 0, 0, 0));
            }
            bool cash = trnType == LockerClosureCalculator.Cash;
            var ofType = posting.VoucherTrns.Where(v => !cash || v.Voc_Trn_Type == LockerClosureCalculator.Cash).ToList();
            double net = LockerClosureCalculator.R2(ofType.Sum(v => v.Voc_Pmt) - ofType.Sum(v => v.Voc_Rpt));
            if (!LockerClosureCalculator.Near(net, fresh.NetAmount))
                throw new EcsRecoveryException($"Locker {lockerNo}: the posting ₹{net:N2} does not match the net ₹{fresh.NetAmount:N2}. Reject it and re-initiate.");

            // --- the deposit TD (§5.2) ---
            if (fresh.DepositId != 0)
            {
                var td = await repo.GetTermDepositAsync(fresh.DepositId, brCode)
                    ?? throw new EcsRecoveryException($"Locker {lockerNo}: its deposit is not found. Reject the closure.");
                td.AccountClosed = true;
                posting.TermDepositTrns.Add(new TermDeposit_Trn
                {
                    TDTrn_Id = 0,                      // assigned by AddTermDepositTrnListAsync (MAX+1)
                    Trn_Date = date,
                    TD_Id = fresh.DepositId,
                    DepositDemandAmount = 0,
                    DepositReceiptAmount = 0,
                    MaturityAmount = 0,
                    InterestCalculatedAmount = fresh.InterestToCalculate,
                    InterestAppliedDate = date,
                    InterestPaidAmount = fresh.InterestPayable,
                    DepositPaidAmount = fresh.DepositRefundAmount,
                    PenalCalculatedAmount = 0,
                    PenalAppliedDate = null,
                    PenalReceivedAmount = 0,
                    NoOfInstalments = 0,
                    InstalmentAmount = 0,
                    LastInstalmentDate = null,
                    LastPaymentDate = date,
                    TD_OE = false,
                    TD_Delete = false,
                    Voc_Id = vocId,
                    Usr_Id = usrId,
                    Yr_Id = yrId,
                    Trn_SlNo = 0,                      // assigned by AddTermDepositTrnListAsync
                    Demand_Id = 0,
                    TDCalc_Id = 0,
                    BrCode = brCode,
                    Voc_Status = "V"
                });
            }

            // --- the allotment, its closure row, the rent recovered and the locker (§5.2) ---
            var allotment = await repo.GetAllotmentAsync(fresh.AllotmentId, brCode)
                ?? throw new EcsRecoveryException($"Locker {lockerNo}: its allotment is not found. Reject the closure.");
            allotment.Status = LockerStatuses.ClosedAllotment;
            allotment.Closure_Date = date;
            allotment.Refund_Amount = Math.Max(0, fresh.NetAmount);

            string? remarks = string.IsNullOrWhiteSpace(staged.Remarks) ? null : staged.Remarks.Trim();
            if (remarks?.Length > RemarksMaxLength) remarks = remarks[..RemarksMaxLength];
            await repo.AddLockerClosureAsync(new Locker_Closures
            {
                Allotment_Id = allotment.Id,
                Closure_Date = date,
                Final_Interest_Calc_Upto = date,
                Total_Interest_Earned = fresh.InterestEarned,
                Pending_Rent_Deducted = fresh.RentDue,
                Deposit_Returned = fresh.DepositRefundAmount,
                Remarks = remarks,
                BrCode = brCode,
                Created_By = usrId,
                Created_At = DateTime.Now
            });

            if (fresh.RentDue > 0)
            {
                await _unitOfWork.LockerRentAdjustments.AddLockerRentAdjustment(new Locker_Rent_Adjustments
                {
                    Id = 0,
                    Allotment_Id = allotment.Id,
                    Rent_Applied_Date = date,
                    Rent_Receivable = 0,
                    Rent_Received_Date = date,
                    Rent_Adjusted_From_Interest = 0,
                    Rent_Received = fresh.RentDue,
                    BrCode = brCode,
                    Created_By = usrId,
                    Created_At = DateTime.Now,
                    Voc_Id = vocId
                });
            }

            var locker = await _unitOfWork.Lockers.GetLockerAsync(allotment.Locker_Id, brCode)
                ?? throw new EcsRecoveryException($"Locker {lockerNo} is not found in this branch. Reject the closure.");
            if (!await repo.OtherActiveAllotmentExistsAsync(locker.Id, allotment.Id, brCode))
                locker.Status = LockerStatuses.Vacant;

            return posting;
        }
    }
}
