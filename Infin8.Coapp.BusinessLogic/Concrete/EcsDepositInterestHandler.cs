using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic;

public sealed partial class EcsDepositInterestHandler(IUnitOfWork work)
{
    private EcsDepositInterestRepository Repository => work.DepositInterest;
    public async Task<bool> IsEcs(string branch) => (await work.General.GetSocietyData(branch))?.Bank_Type == 3;

    public async Task<bool> CanView(string branch, decimal user, IEnumerable<string> roles) =>
        !string.IsNullOrEmpty(branch) && await IsEcs(branch) &&
        (roles.Contains("Admin") || roles.Contains("Checker") ||
            (roles.Contains("Maker") && await Repository.MakerAllowed(branch,user)));

    private sealed class Account
    {
        public TermDeposit_Master Master { get; }
        public TermDeposit_Schemes Scheme { get; }
        public bool Daily { get; }
        public decimal Calculated { get; }
        public decimal Paid { get; }
        public DateTime? Applied { get; }
        public string Method { get; }
        public string? Warning { get; }
        public EcsDepositInterestCalculator Calculator { get; }

        public Account(DepositBook book, TermDeposit_Master m, TermDeposit_Schemes s, DateTime day)
        {
            Daily = book.Cutover.HasValue;
            Master = m;
            Scheme = s;
            var rule = book.Rules.GetValueOrDefault(m.TD_Id);
            var history = book.Rows[m.TD_Id];
            Calculated = history.Sum(t => (decimal)t.InterestCalculatedAmount);
            Paid = history.Sum(t => (decimal)t.InterestPaidAmount);
            var interest = history.Where(t => t.InterestCalculatedAmount != 0 && !book.DailyIds.Contains(t.TDTrn_Id) &&
                (rule?.ReconciledThroughId is not decimal marker || t.TDTrn_Id > marker)).ToList();
            Applied = interest.Max(x => x.InterestAppliedDate)?.Date ?? rule?.NextUncounted?.Date;
            Method = rule?.Method ?? (s.TDSchemeType != "R" && m.CompoundFrequency == 1 ? "unverified" : "contract");
            if (Method is "unverified" or "review" || Applied > day || Applied > m.MaturityDate ||
                (s.TDSchemeType != "R" && (Calculated > (decimal)m.MaturityAmount - (decimal)m.DepositAmount ||
                    (history.Any(t => t.InterestCalculatedAmount != 0 && !book.DailyIds.Contains(t.TDTrn_Id)) && Applied == null))) || Applied < m.ValueDate.Date ||
                interest.Any(x => !x.InterestAppliedDate.HasValue) || m.MaturityDate <= m.ValueDate ||
                m.DepositAmount <= 0 || m.RateOfInterest < 0)
                throw new EcsRecoveryException($"Deposit {m.TD_No}: reconcile calculated {Calculated:N2}, paid {Paid:N2} and contract terms before processing.");
            if (!book.Ledgers.Contains(s.Led_Id) || !book.Ledgers.Contains(s.IntLed_Id))
                Warning = $"{m.BrCode} / {s.TDScheme_Name} / {m.TD_No}: check " +
                    (!book.Ledgers.Contains(s.Led_Id) ? "principal (Led_Id)" : "interest (IntLed_Id)") + " ledger.";
            Calculator = new(m,s.TDSchemeType!, Method == "legacy",Calculated,
                history.Sum(x => (decimal)x.DepositReceiptAmount),Applied);
        }

        public DepositInterestLine Line(DateTime cutoff, List<InterestPeriod> fresh) =>
            new(Master.TD_Id, Master.TD_No, Master.Mem_Id, Master.TDH_Name, Scheme.TDSchemeType!,
                Scheme.TDScheme_Name, Master.ValueDate, Master.MaturityDate, Master.RateOfInterest,
                Scheme.Led_Id, Scheme.IntLed_Id, Method, fresh.LastOrDefault()?.Due ?? Applied,
                Calculated + fresh.Sum(x => x.Amount), Paid, Calculator.Earned(cutoff), Warning);
    }

    public async Task CloseAsync(DtoDayProcess process)
    {
        var branch = process.BrCode!;
        var day = process.ProcessDate.Date;
        if ((await work.MemberDepositPayment.GetBusinessDayAsync(branch))?.Calendar_Date != day ||
            await Repository.CalendarDaysAsync(branch,day,process.YrId) != DateTime.DaysInMonth(day.Year,day.Month)-day.Day+1)
            throw new EcsRecoveryException("Check the open day, year and branch calendar through month-end.");
        bool closing = await work.EcsDemand.IsLastBusinessDayOfMonthAsync(day,branch);
        bool annual = closing && day.Month == 3;
        var cutoff = new DateTime(day.Year,4,1);
        var book = await Repository.ReadAsync(branch,day);
        if (book.Cutover.HasValue)
        {
            await CloseDailyAsync(process,book,closing);
            return;
        }
        List<TermDeposit_Trn> rows = [];
        List<DepositInterestLine> lines = [];
        List<string> warnings = [];
        foreach (var m in book.Accounts)
        {
            if (!book.Schemes.TryGetValue(m.TDScheme_Id,out var scheme))
            {
                warnings.Add($"{branch} / {m.TD_No}: missing scheme {m.TDScheme_Id}");
                continue;
            }
            if (scheme.TDSchemeType is not ("F" or "R" or "C")) continue;
            var a = new Account(book,m,scheme,day);
            if (a.Warning != null) warnings.Add(a.Warning);
            var fresh = a.Calculator.Due(day);
            foreach (var p in fresh)
                rows.Add(new() { TD_Id=m.TD_Id, InterestCalculatedAmount=(double)p.Amount, InterestAppliedDate=p.Due });
            if (annual) lines.Add(a.Line(cutoff,fresh));
        }
        if (warnings.Count > 0)
        {
            process.Message = string.Join(" ",warnings);
            if (closing) throw new EcsRecoveryException(process.Message);
        }
        await Repository.RecordAsync(branch,day,process.Created_By,process.YrId,rows);
        if (annual)
        {
            var snapshot = new DepositSchedule(day,cutoff.AddDays(-1),process.YrId,true,lines);
            Repository.Save(new AnnualDepositSchedule { BrCode=branch, Yr_Id=process.YrId, Usr_Id=process.Created_By,
                BusinessDate=day, Payload=JsonSerializer.Serialize(snapshot) });
        }
        await work.CompleteAsync();
    }

    public async Task<DepositSchedule> ScheduleAsync(string branch, DateTime day)
    {
        var stored = await Repository.SnapshotAsync(branch,day);
        if (stored==null && day.Month==3 && day.Day==31)
        {
            var close=(await Repository.HistoryAsync(branch)).SingleOrDefault(d=>d.Year==day.Year && d.Month==3);
            if (close!=default) stored=await Repository.SnapshotAsync(branch,close);
        }
        if (stored != null) return JsonSerializer.Deserialize<DepositSchedule>(stored)!;
        var book = await Repository.ReadAsync(branch,day,historical:true);
        if (book.Cutover.HasValue) return await DailyScheduleAsync(branch,day,day,book);
        List<DepositInterestLine> lines = [];
        foreach (var m in book.Accounts)
        {
            if (!book.Schemes.TryGetValue(m.TDScheme_Id,out var s) || s.TDSchemeType is not ("F" or "R" or "C")) continue;
            var history = book.Rows[m.TD_Id];
            if (!history.Any() || history.Sum(x => x.DepositReceiptAmount-x.DepositPaidAmount) <= 0) continue;
            var account = new Account(book,m,s,day);
            lines.Add(account.Line(day.AddDays(1),[]));
        }
        return new(day,day,0,false,lines);
    }

    public Task<List<LaterDepositPayment>> LaterPaymentsAsync(string branch, DepositSchedule schedule, DateTime through) =>
        Repository.LaterPaymentsAsync(branch, schedule.Through, through,
            schedule.Lines.Where(x => x.Unpaid > 0 || x.Recorded > 0).Select(x => x.Id).ToArray());

    public Task<List<DateTime>> HistoryAsync(string branch) => Repository.HistoryAsync(branch);
    public Task<List<DepositMovement>> MovementsAsync(string branch, DateTime day) => Repository.MovementsAsync(branch,day);
}
