using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic;

public sealed partial class EcsDepositInterestHandler
{
    private static DtoTermDepositFixedDepositPayment Payment(int id,string json) =>
        id == 9 ? JsonbObject.ConvertFromJsonForNewFixedDepositRenewal(json).FixedDepositPayment!
            : JsonbObject.ConvertFromJsonForNewFixedDepositPayment(json);

    public async Task<List<DropdownItem>> AvailableAsync(decimal member, string branch, DateTime? renewal)
    {
        var day = await work.MemberDepositPayment.GetBusinessDayAsync(branch);
        if (day == null) return [];
        var data = await work.MemberDepositPayment.GetTermDepositsAsync(member, branch, day.Calendar_Date);
        var pending = await Repository.PendingAsync(branch,0);
        if (pending.Any(x => x.Related_Account_Id == 27 && x.Member_Id == member)) return [];
        var blocked = pending.Where(x => x.Related_Account_Id != 27)
            .SelectMany(x => Payment(x.Related_Account_Id,x.Related_Account_Data!).Fixed_Deposit_Datas!)
            .Select(f => f.FD_Id).ToHashSet();
        var schemes = data.Schemes.Where(x => x.TDSchemeType is "C" or "F").Select(x => x.TDScheme_Id).ToHashSet();
        return data.Accounts.Select(x => x.Account).Where(m => schemes.Contains(m.TDScheme_Id) && !blocked.Contains(m.TD_Id)
            && (!renewal.HasValue || m.MaturityDate <= day.Calendar_Date)).OrderBy(m => m.TD_No)
            .Select(m => new DropdownItem { Value=m.TD_Id.ToString(),Text=m.TD_No }).ToList();
    }

    private async Task<List<Account>> LoadAsync(decimal[] ids, DateTime day, int kind, string branch,
        decimal exclude, decimal? member)
    {
        if (ids.Length == 0 || ids.Distinct().Count() != ids.Length || kind is not (7 or 8 or 9) ||
            (await work.MemberDepositPayment.GetBusinessDayAsync(branch))?.Calendar_Date != day)
            throw new EcsRecoveryException("Check the deposit selection and open business date.");
        var book = await Repository.ReadAsync(branch,day,ids);
        var pending = await Repository.PendingAsync(branch,exclude);
        List<Account> accounts = [];
        foreach (var id in ids)
        {
            var m = book.Accounts.SingleOrDefault(x => x.TD_Id == id);
            if (m == null || !book.Schemes.TryGetValue(m.TDScheme_Id,out var s) ||
                s.TDSchemeType is not ("F" or "C") || (kind == 9 && day < m.MaturityDate) ||
                (member.HasValue && m.Mem_Id != member && !await Repository.HolderAsync(branch,id,member.Value)))
                throw new EcsRecoveryException("Deposit unavailable, closed or ineligible for this transaction.");
            if (pending.Any(x => x.Related_Account_Id == 27 ? x.Member_Id == m.Mem_Id :
                Payment(x.Related_Account_Id,x.Related_Account_Data!).Fixed_Deposit_Datas!.Any(f => f.FD_Id == id)))
                throw new EcsRecoveryException($"FD {m.TD_No} is already pending settlement.");
            var a = new Account(book,m,s,day);
            if (a.Warning != null) throw new EcsRecoveryException(a.Warning);
            accounts.Add(a);
        }
        return accounts;
    }

    private async Task<FDDetailsVM> QuoteAsync(Account a, DateTime day, int kind, string branch)
    {
        var m = a.Master;
        var due = a.Calculator.Due(day);
        var fresh = due.Sum(p => p.Amount);
        var boundary = due.LastOrDefault()?.Due ?? a.Applied;
        double rate = m.RateOfInterest;
        if (kind == 8 && day < m.MaturityDate)
        {
            var data = await work.MemberDepositPayment.GetTermDepositsAsync(m.Mem_Id,branch,day);
            decimal earned = MemberDepositPaymentHandler.FixedDepositInterest(m,data,day,out rate,a.Method)
                ?? throw new EcsRecoveryException($"FD {m.TD_No}: missing rate or foreclosure rule.");
            fresh = earned - a.Calculated;
            boundary = day;
        }
        decimal payable = a.Calculated + fresh - a.Paid;
        DateOnly? next = null;
        if (a.Daily)
        {
            var position = EcsDailyDepositInterest.Position(m,a.Scheme.TDSchemeType!,DateOnly.FromDateTime(day),
                a.Calculated,a.Paid,kind == 8 && day < m.MaturityDate ? a.Calculated + fresh : null);
            payable = position.Due;
            fresh = position.Fresh;
            boundary = position.Applied?.ToDateTime(TimeOnly.MinValue);
            next = position.NextDue;
            if (kind == 7 && payable < 0) throw new EcsRecoveryException("Reconcile previously paid interest.");
        }
        return new FDDetailsVM {
            DailyAccrual=a.Daily, NextInterestDue=next,
            FDId=m.TD_Id, FDNo=m.TD_No, FDSchemeId=m.TDScheme_Id, TDScheme_Name=a.Scheme.TDScheme_Name,
            TDH_Name=m.TDH_Name, TDH_Age=m.TDH_Age, FDValueDate=m.ValueDate, FDAmount=m.DepositAmount,
            FDPrdInMonths=m.PeriodInMonths, FDPrdInDays=m.PeriodInDays, FDIntPayableFrequency=m.InterestPayableFrequency,
            FDCompoundFrequency=m.CompoundFrequency, FDROI=m.RateOfInterest, FDIsDiscountRate=m.IsDiscountRate,
            FDMaturityAmount=m.MaturityAmount, FDMaturityDate=m.MaturityDate, FDIntAlreadyCalculated=(double)a.Calculated,
            FDIntAlreadyPaid=(double)a.Paid, FDIntAlreadyCalculatedDate=a.Applied, FDIntCalculatedNow=(double)fresh,
            FDIntCalculatedDateNow=boundary, FDIntPayable=(double)payable,
            FDAmountRefund=kind == 7 ? 0 : m.DepositAmount, FDROIApplied=rate
        };
    }

    public async Task<List<FDDetailsVM>> PreviewAsync(decimal[] ids, DateTime day, int kind, string branch)
    {
        List<FDDetailsVM> results = [];
        foreach (var account in await LoadAsync(ids,day,kind,branch,0,null))
            results.Add(await QuoteAsync(account,day,kind,branch));
        return results;
    }

    private static bool Changed(double x, double y) => !double.IsFinite(x) || Math.Abs(x-y) >= 0.005;

    public async Task CheckAsync(int kind, string json, decimal member, DateTime day, string branch,
        decimal exclude, double cash, List<Fin_Voucher_Trn>? postings = null, decimal voucher = 0,
        decimal user = 0, decimal year = 0, string status = "", HashSet<decimal>? seen = null)
    {
        var dto = Payment(kind,json);
        var lines = dto.Fixed_Deposit_Datas!;
        var renewal = kind == 9 ? JsonbObject.ConvertFromJsonForNewFixedDepositRenewal(json) : null;
        if (renewal != null && (renewal.Transaction_Date != day || renewal.Mem_Id != member))
            throw new EcsRecoveryException("Check the renewal date and member.");
        double renewed = renewal?.FixedDepositCreate?.Deposit_Amount ?? 0;
        List<Fin_Voucher_Trn> splits = [];
        if (cash < 0 || Changed(cash,dto.CashOrAdjustment == 1 ? dto.Net_Payable - renewed : 0) ||
            dto.Mem_Id != member || dto.Transaction_Date != day ||
            Changed(dto.Total_Deposit_Payable,lines.Sum(x => x.Deposit_Refund)) ||
            Changed(dto.Total_Interest_Payable,lines.Sum(x => x.Total_Interest_Payable)) ||
            Changed(dto.Net_Payable,dto.Total_Deposit_Payable + dto.Total_Interest_Payable -
                dto.Total_Loan_Interest_Receipt - dto.Total_Loan_Principal_Receipt))
            throw new EcsRecoveryException("Deposit settlement totals or date changed. Initiate again.");
        var accounts = await LoadAsync(lines.Select(x => x.FD_Id).ToArray(),day,kind,branch,exclude,member);
        foreach (var a in accounts)
        {
            var q = await QuoteAsync(a,day,kind,branch);
            var line = lines.Single(x => x.FD_Id == q.FDId);
            if (seen?.Add(q.FDId) == false || line.Maturity_Date != q.FDMaturityDate ||
                Changed(line.Rate_Of_Interest_Applied,q.FDROIApplied) || Changed(line.Deposit_Refund,q.FDAmountRefund) ||
                Changed(line.Current_Interest_Calculated,q.FDIntCalculatedNow) ||
                line.Current_Interest_Applied_Date != q.FDIntCalculatedDateNow ||
                Changed(line.Total_Interest_Payable,q.FDIntPayable) ||
                Changed(line.Previous_Interest_Paid,q.FDIntAlreadyPaid) ||
                Changed(line.Previous_Interest_Calculated,q.FDIntAlreadyCalculated) ||
                Changed(line.Total_Payable,q.FDIntPayable+q.FDAmountRefund) ||
                (kind == 7 && q.FDIntPayable <= 0))
                throw new EcsRecoveryException($"FD {q.FDNo} changed or has no eligible interest. Reject and initiate again.");
            void Post(decimal ledger,double receipt,double payment,int mode)
            {
                if (receipt == 0 && payment == 0) return;
                splits.Add(GetModalObject.GetFinVoucherTrObject(voucher,ledger,receipt,payment,mode,
                    $"{dto.Member_No} {dto.Member_Name} FD No {q.FDNo}",false,user,year,status,
                    $"TD No: {q.FDNo}",member,branch));
            }
            void Debit(decimal ledger,double amount)
            {
                var direct = Math.Min(amount,cash);
                Post(ledger,0,direct,1);
                Post(ledger,0,Math.Round(amount-direct,2),2);
                cash = Math.Round(cash-direct,2);
            }
            Debit(a.Scheme.Led_Id,q.FDAmountRefund);
            if (q.FDIntPayable >= 0) Debit(a.Scheme.IntLed_Id,q.FDIntPayable);
            else
            {
                var ledger = (await work.MapGeneral.GetMapGeneralAsync(branch)).FD_Excess_IntPaid_Id;
                if (!(await Repository.LedgersAsync(branch)).Contains(ledger))
                    throw new EcsRecoveryException("Configure the branch excess FD interest recovery ledger.");
                Post(ledger,-q.FDIntPayable,0,2);
            }
        }
        if (Math.Abs(cash) >= 0.005) throw new EcsRecoveryException("Invalid cash payment for deposit.");
        if (postings == null) return;
        foreach (var group in splits.GroupBy(x => (x.Led_Id, x.Voc_Trn_Type, Credit: x.Voc_Rpt > 0)))
        {
            var entry = group.First();
            entry.Description = string.Join(", ", group.Select(x => x.Description).Distinct());
            entry.Voc_Rpt = Math.Round(group.Sum(x => x.Voc_Rpt), 2);
            entry.Voc_Pmt = Math.Round(group.Sum(x => x.Voc_Pmt), 2);
            postings.Add(entry);
        }
    }

    public async Task ValidateOpeningAsync(TermDeposit_Master m)
    {
        var book = await Repository.ReadAsync(m.BrCode!,m.ValueDate,[]);
        if (!book.Schemes.TryGetValue(m.TDScheme_Id,out var scheme) ||
            scheme.TDSchemeType is not ("F" or "C") || !book.Ledgers.Contains(scheme.Led_Id) ||
            !book.Ledgers.Contains(scheme.IntLed_Id) || (scheme.TDSchemeType == "C" && m.InterestPayableFrequency is not (0 or 13)))
            throw new EcsRecoveryException("Check deposit scheme, terms and ledger mappings.");
        if ((m.CompoundFrequency == 1 || m.InterestPayableFrequency is 0 or 13) && Changed(m.MaturityAmount,m.DepositAmount +
            (double)EcsDepositInterestCalculator.Cumulative((decimal)m.DepositAmount,(decimal)m.RateOfInterest,
                m.ValueDate,m.MaturityDate,m.PeriodInMonths > 0 ? m.CompoundFrequency : 0,false)))
            throw new EcsRecoveryException("Contract maturity amount changed. Recalculate the deposit.");
    }
}
