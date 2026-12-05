using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public class ReportsTermDepositsRepository(CSISContext db) : Repository<Reports_Master>(db), IReportsTermDepositsRepository
{
    private IQueryable<TermDeposit_Master> Deposits(string branch) =>
        db.TermDeposit_Master.Where(m => m.BrCode == branch && !m.TD_Delete && m.Voc_Status == "V");

    private IQueryable<TermDeposit_Trn> Postings(string branch) =>
        db.TermDeposit_Trn.Where(t => t.BrCode == branch && !t.TD_Delete && t.Voc_Status == "V");

    private IQueryable<TermDeposit_Schemes> Schemes(string type, string branch) =>
        db.TermDeposit_Schemes.Where(s => s.BrCode == branch && s.TDSchemeType == type);

    public Task<List<DropdownItem>> GetTDNos(string type, DateTime from, DateTime to, string branch) =>
        RegisterChoices(null, type, from, to, branch);

    public Task<List<DropdownItem>> GetTDNos(decimal member, string type, DateTime from, DateTime to, string branch) =>
        RegisterChoices(member, type, from, to, branch);

    private Task<List<DropdownItem>> RegisterChoices(decimal? member, string type, DateTime from, DateTime to, string branch)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        var postings = Postings(branch);
        return (from m in Deposits(branch)
                join s in Schemes(type, branch) on m.TDScheme_Id equals s.TDScheme_Id
                where (member == null || m.Mem_Id == member) &&
                      ((m.ValueDate >= start && m.ValueDate < end) ||
                       postings.Any(t => t.TD_Id == m.TD_Id && t.Trn_Date >= start && t.Trn_Date < end) ||
                       postings.Where(t => t.TD_Id == m.TD_Id && t.Trn_Date < start)
                           .Sum(t => t.DepositReceiptAmount - t.DepositPaidAmount) > 0)
                orderby m.TD_No, m.TD_Id
                select new DropdownItem { Value = m.TD_Id.ToString(), Text = m.TD_No }).ToListAsync();
    }

    public Task<List<rptTermDepositRegister>> GetTermDepositRegister(List<decimal> ids, DateTime from, DateTime to, string type, string branch)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        var postings = Postings(branch).Where(t => ids.Contains(t.TD_Id) && t.Trn_Date < end);
        var opening = from t in postings
                      where t.Trn_Date < start
                      group t by t.TD_Id into g
                      select new {
                          TD_Id = g.Key, Trn_Date = g.Max(t => t.Trn_Date), Sequence = 0m,
                          DepositReceiptAmount = g.Sum(t => t.DepositReceiptAmount),
                          DepositPaidAmount = g.Sum(t => t.DepositPaidAmount),
                          InterestCalculatedAmount = g.Sum(t => t.InterestCalculatedAmount),
                          InterestAppliedDate = g.Max(t => t.InterestAppliedDate),
                          InterestPaidAmount = g.Sum(t => t.InterestPaidAmount),
                          PenalCalculatedAmount = g.Sum(t => t.PenalCalculatedAmount),
                          PenalAppliedDate = g.Max(t => t.PenalAppliedDate),
                          PenalReceivedAmount = g.Sum(t => t.PenalReceivedAmount)
                      };
        var movements = from t in postings
                        where t.Trn_Date >= start && (t.DepositReceiptAmount != 0 || t.DepositPaidAmount != 0 ||
                              t.InterestCalculatedAmount != 0 || t.InterestPaidAmount != 0 ||
                              t.PenalCalculatedAmount != 0 || t.PenalReceivedAmount != 0)
                        select new {
                            t.TD_Id, t.Trn_Date, Sequence = t.TDTrn_Id, t.DepositReceiptAmount, t.DepositPaidAmount,
                            t.InterestCalculatedAmount, t.InterestAppliedDate, t.InterestPaidAmount,
                            t.PenalCalculatedAmount, t.PenalAppliedDate, t.PenalReceivedAmount
                        };

        return (from x in opening.Concat(movements)
                join y in Deposits(branch) on x.TD_Id equals y.TD_Id
                join z in db.mem_master on y.Mem_Id equals z.mem_id
                join a in Schemes(type, branch) on y.TDScheme_Id equals a.TDScheme_Id
                where z.brcode == branch
                orderby y.TD_No, y.TD_Id, x.Trn_Date, x.Sequence
            select new rptTermDepositRegister
            {
                // Map properties from x, y, z, and a to rptTermDepositRegister
                TD_Id = x.TD_Id,
                Trn_Date = x.Trn_Date,
                DepositReceiptAmount = x.DepositReceiptAmount,
                DepositPaidAmount = x.DepositPaidAmount,
                InterestCalculatedAmount = x.InterestCalculatedAmount,
                InterestAppliedDate = x.InterestAppliedDate,
                InterestPaidAmount = x.InterestPaidAmount,
                PenalCalculatedAmount = x.PenalCalculatedAmount,
                PenalAppliedDate = x.PenalAppliedDate,
                PenalReceivedAmount = x.PenalReceivedAmount,
                Mem_Id = y.Mem_Id,
                TD_No = y.TD_No,
                TDScheme_Id = y.TDScheme_Id,
                TDH_Name = y.TDH_Name,
                TDH_Age = y.TDH_Age,
                ModeOfOperation = y.ModeOfOperation,
                ValueDate = y.ValueDate,
                DepositAmount = y.DepositAmount,
                PeriodInMonths = y.PeriodInMonths,
                PeriodInDays = y.PeriodInDays,
                RateOfInterest = y.RateOfInterest,
                PenalRate = y.PenalRate,
                MaturityDate = y.MaturityDate,
                MaturityAmount = y.MaturityAmount,
                InterestPayableFrequency = y.InterestPayableFrequency,
                IsDiscountRate = y.IsDiscountRate,
                Nominee1Name = y.Nominee1Name,
                Nominee1Age = y.Nominee1Age,
                Nominee1Relationship = y.Nominee1Relationship,
                Nominee2Name = y.Nominee2Name,
                Nominee2Age = y.Nominee2Age,
                Nominee2Relationship = y.Nominee2Relationship,
                Status = y.Status,
                RenewalTD_No = y.RenewalTD_No,
                MemberNo = z.memberno,
                PerNo = z.perno,
                MemberName = z.membername,
                FatherName = z.fathername,
                PerAdd1 = z.peradd1,
                PerAdd2 = z.peradd2,
                PerAdd3 = z.peradd3,
                MobileNo = z.mobileno,
                PANNo = z.panno,
                AadharNo = z.aadharno,
                SmartCardNo = z.smartcardno,
                memberphoto = z.memberphoto,
                TDScheme_Name = a.TDScheme_Name,
                TDSchemeType = a.TDSchemeType
            }).ToListAsync();
    }

    private IQueryable<rptFDOutstanding> Balances(DateTime date, string type, string branch, decimal? member = null)
    {
        var end = date.Date.AddDays(1);
        var sums = from t in Postings(branch)
                   where t.Trn_Date < end
                   group t by t.TD_Id into g
                   select new {
                       Id = g.Key, Received = g.Sum(t => t.DepositReceiptAmount), Paid = g.Sum(t => t.DepositPaidAmount),
                       Interest = g.Sum(t => t.InterestCalculatedAmount), InterestPaid = g.Sum(t => t.InterestPaidAmount),
                       Applied = g.Max(t => t.InterestAppliedDate), LastDate = g.Max(t => t.Trn_Date)
                   };
        return from b in sums
               join m in Deposits(branch) on b.Id equals m.TD_Id
               join s in Schemes(type, branch) on m.TDScheme_Id equals s.TDScheme_Id
               join h in db.mem_master.Where(h => h.brcode == branch) on m.Mem_Id equals h.mem_id into holders
               from holder in holders.DefaultIfEmpty()
               where member == null || m.Mem_Id == member
               orderby s.TDScheme_Id, m.TD_No, m.TD_Id
               select new rptFDOutstanding {
                   TD_Id = m.TD_Id, TDScheme_Id = s.TDScheme_Id, TDScheme_Name = s.TDScheme_Name, TDSchemeType = type,
                   MemberNo = holder == null ? null : holder.memberno, TD_No = m.TD_No, TDH_Name = m.TDH_Name, ValueDate = m.ValueDate,
                   DepositAmount = m.DepositAmount, MaturityDate = m.MaturityDate, MaturityAmount = m.MaturityAmount,
                   PeriodInMonths = m.PeriodInMonths, PeriodInDays = m.PeriodInDays, RateOfInterest = m.RateOfInterest,
                   DepositReceiptAmount = b.Received, DepositPaidAmount = b.Paid, InterestCalculatedAmount = b.Interest,
                   InterestAppliedDate = b.Applied, InterestPaidAmount = b.InterestPaid, LastTransactionDate = b.LastDate
               };
    }

    public Task<List<rptFDOutstanding>> GetTermDepositOutstanding(DateTime date, string type, string branch) =>
        Balances(date, type, branch).Where(b => b.DepositReceiptAmount > b.DepositPaidAmount).ToListAsync();

    public Task<List<rptFDOutstanding>> GetTermDepositOutstandingIndividual(decimal member, DateTime date, string type, string branch) =>
        Balances(date, type, branch, member).Where(b => b.DepositReceiptAmount > b.DepositPaidAmount).ToListAsync();

    public Task<List<rptTermDepositPayable>> GetTermDepositPayable(DateTime date, string type, string branch) =>
        Payables(date, type, branch, maturity: false);

    public Task<List<rptTermDepositPayable>> GetTermDepositMaturityPayable(DateTime date, string type, string branch) =>
        Payables(date, type, branch, maturity: true);

    private Task<List<rptTermDepositPayable>> Payables(DateTime date, string type, string branch, bool maturity)
    {
        var end = date.Date.AddDays(1);
        var rdMaturity = maturity && type == "R";
        return (from b in Balances(date, type, branch)
                let principal = b.DepositReceiptAmount - b.DepositPaidAmount
                let interest = rdMaturity ? b.MaturityAmount - b.DepositAmount * b.PeriodInMonths
                                          : b.InterestCalculatedAmount - b.InterestPaidAmount
                where maturity ? b.MaturityDate < end && (rdMaturity ? b.DepositPaidAmount == 0 : principal > 0) : interest > 0
                select new rptTermDepositPayable {
                    TD_Id = b.TD_Id, TD_No = b.TD_No, TDScheme_Id = b.TDScheme_Id, TDScheme_Name = b.TDScheme_Name,
                    TDSchemeType = type, TDH_Name = b.TDH_Name, ValueDate = b.ValueDate, MaturityDate = b.MaturityDate,
                    Trn_Date = b.LastTransactionDate, DepositAmount = b.DepositAmount, DepositReceiptAmount = b.DepositReceiptAmount,
                    PeriodInMonths = b.PeriodInMonths, PeriodInDays = b.PeriodInDays, RateOfInterest = b.RateOfInterest,
                    InterestCalculatedAmount = b.InterestCalculatedAmount, InterestPaidAmount = b.InterestPaidAmount,
                    InterestAppliedDate = b.InterestAppliedDate, IntPayable = interest,
                    TotalPayable = rdMaturity ? b.MaturityAmount : maturity ? principal + interest : interest
                }).ToListAsync();
    }

    public Task<List<rptTDNewBetweenDates>> GetTermDepositReceivedDuringPeriod(DateTime from, DateTime to, string type, string branch)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        return (from m in Deposits(branch)
                join s in Schemes(type, branch) on m.TDScheme_Id equals s.TDScheme_Id
                join h in db.mem_master on m.Mem_Id equals h.mem_id
                where h.brcode == branch && m.AccountOpenDate >= start && m.AccountOpenDate < end &&
                      Postings(branch).Any(t => t.TD_Id == m.TD_Id && t.Voc_Id == m.Voc_Id && t.DepositReceiptAmount > 0)
                orderby s.TDScheme_Id, m.TD_No
                select new rptTDNewBetweenDates {
                    TDScheme_Id = s.TDScheme_Id, TDScheme_Name = s.TDScheme_Name, TDSchemeType = type, TD_No = m.TD_No,
                    MemberNo = h.memberno, MemberName = h.membername, TDH_Name = m.TDH_Name, AccountOpenDate = m.AccountOpenDate,
                    ValueDate = m.ValueDate, DepositAmount = m.DepositAmount, PeriodInMonths = m.PeriodInMonths,
                    PeriodInDays = m.PeriodInDays, RateOfInterest = m.RateOfInterest, InterestPayableFrequency = m.InterestPayableFrequency,
                    MaturityDate = m.MaturityDate, MaturityAmount = m.MaturityAmount,
                    TDFrequency = m.InterestPayableFrequency == 0 ? "On maturity" : m.InterestPayableFrequency == 1 ? "Monthly" :
                        m.InterestPayableFrequency == 3 ? "Quarterly" : m.InterestPayableFrequency == 6 ? "Half yearly" :
                        m.InterestPayableFrequency == 12 ? "Annual" : null
                }).ToListAsync();
    }

    public Task<List<rptTDRefundBetweenDates>> GetFDRefundBetweenDated(DateTime from, DateTime to, string type, string branch)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        var refundVouchers = from v in db.Fin_Voucher_Trn
                             join map in db.Map_General on v.Led_Id equals map.FD_Led_Id
                             where map.BrCode == branch && v.BrCode == branch && !v.FinVocTr_Delete &&
                                   v.Voc_Status == "V" && v.Status == "FR" && v.Voc_Pmt > 0
                             select v.Voc_Id;
        return (from t in Postings(branch)
                join m in Deposits(branch) on t.TD_Id equals m.TD_Id
                join s in Schemes(type, branch) on m.TDScheme_Id equals s.TDScheme_Id
                join h in db.mem_master on m.Mem_Id equals h.mem_id
                where h.brcode == branch && t.Trn_Date >= start && t.Trn_Date < end &&
                      t.DepositPaidAmount > 0 && refundVouchers.Contains(t.Voc_Id)
                orderby t.Trn_Date, m.TD_No, t.TDTrn_Id
                select new rptTDRefundBetweenDates {
                    Trn_Date = t.Trn_Date, Voc_Id = t.Voc_Id, TD_Id = m.TD_Id, TD_No = m.TD_No,
                    TDScheme_Id = s.TDScheme_Id, TDScheme_Name = s.TDScheme_Name, Mem_Id = m.Mem_Id,
                    MemberNo = h.memberno, MemberName = h.membername, DepositPaidAmount = t.DepositPaidAmount
                }).ToListAsync();
    }
}
