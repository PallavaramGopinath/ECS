using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.Internal;
using Microsoft.VisualBasic;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Transactions;

namespace Infin8.Coapp.Repository
{
    public class ReportsFinalAccountsRepository : Repository<Reports_Master>, IReportsFinalAccountsRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public ReportsFinalAccountsRepository(CSISContext context) : base(context)
        {
        }

        // Define this class outside your method to ensure type compatibility between the queries
        public async Task<List<rptMemberTrn>> GetRptMemberTrnSchedule(DateTime fromDate, DateTime toDate, int trnType, string brCode)
        {
            var end = toDate.Date.AddDays(1);
            var paymentBalance = trnType is 1 or 5;
            var rows = await (from t in CSISContext.Mem_Trn
                              join m in CSISContext.mem_master on t.Mem_Id equals m.mem_id
                              join l in CSISContext.Fin_Ledger on t.Led_Id equals l.Led_Id
                              where t.BrCode == brCode && m.brcode == brCode && l.BrCode == brCode
                                 && !t.MemTrn_Delete && t.Voc_Status == "V" && t.Trn_Type == trnType && t.Trn_Date < end
                              group t by new { t.Mem_Id, t.Led_Id, t.Trn_Type, l.Led_Name, m.memberno, m.perno, m.membername } into g
                              orderby g.Key.Led_Id, g.Key.memberno, g.Key.Mem_Id
                              select new rptMemberTrn {
                                  Mem_Id = g.Key.Mem_Id, Led_Id = g.Key.Led_Id, Led_Name = g.Key.Led_Name, Trn_Type = g.Key.Trn_Type,
                                  MemberNo = g.Key.memberno, PerNo = g.Key.perno, MemberName = g.Key.membername,
                                  Amt_OB = g.Sum(t => t.Trn_Date < fromDate ? t.Rpt_Amt - t.Pmt_Amt : 0),
                                  Rpt_Amt = g.Sum(t => t.Trn_Date >= fromDate ? t.Rpt_Amt : 0),
                                  Pmt_Amt = g.Sum(t => t.Trn_Date >= fromDate ? t.Pmt_Amt : 0)
                              }).ToListAsync();
            foreach (var row in rows)
            {
                if (paymentBalance) row.Amt_OB = -row.Amt_OB;
                var movement = row.Rpt_Amt - row.Pmt_Amt;
                row.Amt_CB = row.Amt_OB + (paymentBalance ? -movement : movement);
            }
            return rows.Where(r => Math.Round(r.Amt_OB, 2) != 0 || Math.Round(r.Rpt_Amt, 2) != 0 || Math.Round(r.Pmt_Amt, 2) != 0).ToList();
        }

        public async Task<List<rptFALoanOutstanding>> GetLoanOutstandingForFA_HL(DateTime fromDate, DateTime toDate, int loanType, string brCode)
        {
            var end = toDate.Date.AddDays(1);
            var postings = from t in CSISContext.Loan_Trn
                           join m in CSISContext.Loan_Master on t.Loan_Id equals m.Loan_Id
                           where t.BrCode == brCode && m.BrCode == brCode && !t.TrnTr_Delete && t.Voc_Status == "V"
                              && !m.Loan_Delete && m.Loan_Type == loanType && t.Trn_Date < end
                           select new { t, m };
            var grouped = await (from p in postings
                                 join h in CSISContext.mem_master on p.m.Mem_Id equals h.mem_id
                                 join s in CSISContext.Loan_Schemes on p.m.Scheme_Id equals s.Scheme_Id
                                 where h.brcode == brCode && s.BrCode == brCode
                                 group p.t by new { p.m.Loan_Id, p.m.Loan_No, p.m.San_Date, p.m.Roi, p.m.Prl_Prd,
                                     p.m.Mem_Id, p.m.Scheme_Id, s.Scheme_Name, h.office_id, h.memberno, h.membername, h.perno, h.token_personno } into g
                                 orderby g.Key.Scheme_Id, g.Key.Loan_No, g.Key.Loan_Id
                                 select new {
                                     g.Key, InPeriod = g.Count(t => t.Trn_Date >= fromDate),
                                     PrincipalOB = g.Sum(t => t.Trn_Date < fromDate ? t.Disb_Amt - t.PrlColl_Amt : 0),
                                     InterestOB = g.Sum(t => t.Trn_Date < fromDate ? t.IntCalc_Amt - t.IntColl_Amt : 0),
                                     PenalOB = g.Sum(t => t.Trn_Date < fromDate ? t.PICalc_Amt - t.PIColl_Amt : 0),
                                     IodOB = g.Sum(t => t.Trn_Date < fromDate ? t.IODCalc_Amt - t.IODColl_Amt : 0),
                                     Disbursed = g.Sum(t => t.Disb_Amt), Collected = g.Sum(t => t.PrlColl_Amt),
                                     Demand = g.Sum(t => t.Prl_Sched), PeriodDemand = g.Sum(t => t.Trn_Date >= fromDate ? t.Prl_Sched : 0),
                                     Issued = g.Sum(t => t.Trn_Date >= fromDate ? t.Disb_Amt : 0),
                                     Receipts = g.Sum(t => t.Trn_Date >= fromDate ? t.PrlColl_Amt : 0),
                                     Interest = g.Sum(t => t.Trn_Date >= fromDate ? t.IntCalc_Amt : 0),
                                     InterestPaid = g.Sum(t => t.Trn_Date >= fromDate ? t.IntColl_Amt : 0),
                                     Penal = g.Sum(t => t.Trn_Date >= fromDate ? t.PICalc_Amt : 0),
                                     PenalPaid = g.Sum(t => t.Trn_Date >= fromDate ? t.PIColl_Amt : 0),
                                     Iod = g.Sum(t => t.Trn_Date >= fromDate ? t.IODCalc_Amt : 0),
                                     IodPaid = g.Sum(t => t.Trn_Date >= fromDate ? t.IODColl_Amt : 0),
                                     DisbDate = g.Max(t => t.Disb_Date), LastIssue = g.Max(t => t.Disb_Amt > 0 ? (DateTime?)t.Trn_Date : null),
                                     InterestDate = g.Max(t => t.IntCalc_Date), PenalDate = g.Max(t => t.PICalc_Date),
                                     LastCharge = g.Max(t => t.IntCalc_Amt > 0 ? t.IntCalc_Date : null)
                                 }).ToListAsync();
            var instalmentLoan = loanType is 1 or 6;
            var demands = instalmentLoan ? await postings.Where(p => p.t.Prl_Sched > 0)
                .OrderBy(p => p.t.Due_Date ?? p.t.Trn_Date)
                .Select(p => new { p.t.Loan_Id, Date = p.t.Due_Date ?? p.t.Trn_Date, p.t.Prl_Sched }).ToListAsync() : [];
            var byLoan = demands.ToLookup(d => d.Loan_Id);
            var maturities = loanType is 3 or 4 ? await (
                from link in CSISContext.Lien_Trn
                join td in CSISContext.TermDeposit_Master on link.TD_Id equals td.TD_Id
                where link.BrCode == brCode && td.BrCode == brCode && !link.LienTr_Delete && !td.TD_Delete
                group td by link.Loan_Id into g select new { Id = g.Key, Due = g.Min(td => td.MaturityDate) }
            ).ToDictionaryAsync(x => x.Id, x => x.Due) : [];

            var offices = await CSISContext.Refer_Data.Where(x => x.BrCode == brCode)
                .ToDictionaryAsync(x => x.ReferId, x => x.ReferName);
            List<rptFALoanOutstanding> rows = [];
            foreach (var g in grouped)
            {
                if (g.InPeriod == 0 && Math.Round(g.PrincipalOB, 2) == 0 && Math.Round(g.InterestOB, 2) == 0
                    && Math.Round(g.PenalOB, 2) == 0 && Math.Round(g.IodOB, 2) == 0) continue;
                var k = g.Key;
                var row = new rptFALoanOutstanding {
                    Loan_Id = k.Loan_Id, Loan_No = k.Loan_No, Mem_Id = k.Mem_Id, MemberNo = k.memberno, MemberName = k.membername,
                    OfficeId = k.office_id, ReferName = offices.GetValueOrDefault(k.office_id),
                    PerNo = k.perno, Token_PersonNo = k.token_personno ?? k.perno, San_Date = k.San_Date, Roi = k.Roi,
                    Scheme_Id = k.Scheme_Id, Scheme_Name = k.Scheme_Name, Disb_Amt = g.Disbursed, PrlPayment = g.Issued,
                    Prl_OB = g.PrincipalOB, PrlColl_Amt = g.Receipts, Prl_OS = g.PrincipalOB + g.Issued - g.Receipts,
                    Prl_OD = Math.Max(0, Math.Round(g.Demand - g.Collected, 2)), Prl_Sched = g.PeriodDemand,
                    Int_OB = g.InterestOB, IntCalc_Amt = g.Interest, IntColl_Amt = g.InterestPaid, Int_Bal = g.InterestOB + g.Interest - g.InterestPaid,
                    PI_OB = g.PenalOB, PICalc_Amt = g.Penal, PIColl_Amt = g.PenalPaid, PI_Bal = g.PenalOB + g.Penal - g.PenalPaid,
                    IOD_OB = g.IodOB, IODCalc_Amt = g.Iod, IODColl_Amt = g.IodPaid, IOD_Bal = g.IodOB + g.Iod - g.IodPaid
                };
                var issue = g.DisbDate ?? g.LastIssue ?? k.San_Date;
                var due = maturities.GetValueOrDefault(k.Loan_Id, issue.AddMonths(k.Prl_Prd));
                double Accrual(DateTime start, DateTime until) =>
                    Utilities.Calculate_Interest(Math.Max(0, row.Prl_OS), k.Roi, (until.Date - start.Date).Days);
                if (instalmentLoan)
                {
                    if (row.Prl_OD > 0)
                    {
                        var remaining = g.Collected;
                        foreach (var demand in byLoan[k.Loan_Id])
                        {
                            if (remaining < demand.Prl_Sched) { due = demand.Date; break; }
                            remaining -= demand.Prl_Sched;
                        }
                    }
                    else row.AccruedInt = Accrual(g.LastCharge ?? g.LastIssue ?? issue, end);
                }
                else if (toDate.Date > due.Date)
                {
                    var last = g.InterestDate ?? issue;
                    row.Int_Bal += Accrual(last, due) + Accrual(last > due ? last : due, end);
                    row.PI_Bal += Accrual(g.PenalDate ?? due, end);
                }
                else
                {
                    row.AccruedInt = row.Int_Bal + Accrual(g.InterestDate ?? issue, end);
                    row.Int_Bal = 0;
                }
                var months = due >= toDate ? 0 : Utilities.GetMonthsBetween(due, toDate);
                if (months <= 3) row.OD3M = row.Prl_OD;
                else if (months <= 6) row.OD3M_6M = row.Prl_OD;
                else if (months <= 12) row.OD7M_12M = row.Prl_OD;
                else if (months <= 24) row.OD13M_24M = row.Prl_OD;
                else if (months <= 36) row.OD25M_36M = row.Prl_OD;
                else row.OD37M_Above = row.Prl_OD;
                rows.Add(row);
            }
            return rows;
        }

        public async Task<List<rptFALoanOutstanding>> GetLoanOutstandingJLFDRD(DateTime fromDate, DateTime toDate, int loanType, string brCode)
        {
            List<rptFALoanOutstanding> loanList = new List<rptFALoanOutstanding>();
            DateTime maxIntCalcDate;
            double intCalc = 0;
            double piCalc = 0;
            DateTime DueDate = toDate;
            DateTime PIFromDate;
            int noOfMonths = 0;
            try
            {
                loanList = await GetLoanOutstandingForFA_HL(fromDate, toDate, loanType, brCode);
                foreach (var loan in loanList)
                {
                    //if(loan.Loan_id == 959 || loan.Loan_id == 971)
                    //{
                    //    errorMessage = "";
                    //}
                    rptLoanOutstanding lnDetails = new rptLoanOutstanding();
                    #region query
                    //lnDetails = await CSISContext.Database.SqlQueryRaw<rptLoanOutstanding>(
                    //    @"SELECT Loan_Master.roi, 
                    //            Loan_Master.prl_prd,
                    //            Max(Loan_Trn.Disb_Date) AS Disb_Date, 
                    //            Max(Loan_Trn.IntCalc_Date) AS IntCalc_Date,
                    //            Max(Loan_Trn.PICalc_Date) AS PICalc_Date
                    //            FROM Loan_Trn INNER JOIN Loan_Master ON Loan_Trn.Loan_id = Loan_Master.Loan_id 
                    //            WHERE Loan_Trn.Loan_id = @loanId AND CAST(Loan_Trn.Trn_Date AS date) <=@toDate AND Loan_Trn.TrnTr_Delete = 0
                    //            GROUP BY Loan_Master.roi,Loan_Master.prl_prd"
                    //        , new NpgsqlParameter("@loanId", loan.Loan_Id)
                    //        , new NpgsqlParameter("@toDate", toDate)).FirstAsync();
                    #endregion

                    #region linq
                    lnDetails = await (from lt in CSISContext.Loan_Trn
                                       join lm in CSISContext.Loan_Master on lt.Loan_Id equals lm.Loan_Id
                                       where lt.Loan_Id == loan.Loan_Id
                                             && lt.Trn_Date.Date <= toDate.Date
                                             && lt.TrnTr_Delete == false
                                             && lt.BrCode == brCode && lt.Voc_Status == "V" 
                                             && lm.BrCode == brCode && lm.Voc_Status == "V"
                                       group new { lt, lm } by new { lm.Roi, lm.Prl_Prd } into g
                                       select new rptLoanOutstanding
                                       {
                                           Roi = g.Key.Roi,
                                           Prl_Prd = g.Key.Prl_Prd,
                                           Disb_Date = g.Max(x => x.lt.Disb_Date)!.Value,
                                           IntCalc_Date = g.Max(x => x.lt.IntCalc_Date),
                                           PICalc_Date = g.Max(x => x.lt.PICalc_Date)
                                       })
                   .FirstAsync();

                    #endregion


                    if (lnDetails.IntCalc_Date == null)
                        maxIntCalcDate = lnDetails.Disb_Date;
                    else
                        maxIntCalcDate = (DateTime)lnDetails.IntCalc_Date;
                    if (loanType == 2 || loanType == 5)
                    {
                        DueDate = Utilities.AddMonths(lnDetails.Disb_Date, lnDetails.Prl_Prd);
                    }
                    if (loanType == 3 || loanType == 4)
                    {
                        #region query
                        //DueDate = await CSISContext.Database.SqlQueryRaw<DateTime>(
                        //    @"SELECT CAST(TermDeposit_Master.MaturityDate as date) AS Due_Date 
                        //        FROM Lien_Tr INNER JOIN TermDeposit_Master ON Lien_Tr.TD_Id = TermDeposit_Master.TD_Id
                        //        WHERE Lien_Tr.Loan_id = @loanId"
                        //    , new NpgsqlParameter("@loanId", loan.Loan_Id)).FirstAsync();
                        #endregion 

                        DueDate = await (from lt in CSISContext.Lien_Trn
                                         join td in CSISContext.TermDeposit_Master on lt.TD_Id equals td.TD_Id
                                         where lt.Loan_Id == loan.Loan_Id
                                         && lt.BrCode == brCode && lt.Voc_Status == "V"
                                         && td.BrCode == brCode && td.Voc_Status == "V"
                                         select td.MaturityDate.Date)
                 .FirstAsync();
                    }
                    if (Utilities.GetNoOfDays(toDate, DueDate) > 0)
                    {
                        intCalc = Utilities.Calculate_Interest(loan.Prl_OS, lnDetails.Roi, Utilities.GetNoOfDays(DueDate, maxIntCalcDate));
                        intCalc += Utilities.Calculate_Interest(loan.Prl_OS, lnDetails.Roi, Utilities.GetNoOfDays(toDate.AddDays(1), DueDate));
                        loan.Int_Bal = loan.IntCalc_Amt - loan.IntColl_Amt + intCalc;
                        if (lnDetails.PICalc_Date != null)
                            PIFromDate = (DateTime)lnDetails.PICalc_Date;
                        else
                            PIFromDate = DueDate;
                        piCalc = Utilities.Calculate_Interest(loan.Prl_OS, lnDetails.Roi, Utilities.GetNoOfDays(toDate.AddDays(1), PIFromDate));
                        loan.PI_Bal = loan.PICalc_Amt - loan.PIColl_Amt + piCalc;
                    }
                    else
                    {
                        intCalc = Utilities.Calculate_Interest(loan.Prl_OS, lnDetails.Roi, Utilities.GetNoOfDays(toDate.AddDays(1), maxIntCalcDate));
                        loan.AccruedInt = loan.IntCalc_Amt - loan.IntColl_Amt + intCalc;
                        loan.Int_Bal = 0;
                    }
                    noOfMonths = Utilities.GetMonthsBetweenDates(DueDate, toDate);

                    if (noOfMonths <= 3)
                        loan.OD3M = loan.Prl_OD;
                    if (noOfMonths > 3 && noOfMonths >= 6)
                        loan.OD3M_6M = loan.Prl_OD;
                    if (noOfMonths > 6 && noOfMonths >= 12)
                        loan.OD7M_12M = loan.Prl_OD;
                    if (noOfMonths > 13 && noOfMonths <= 24)
                        loan.OD25M_36M = loan.Prl_OD;
                    if (noOfMonths > 24 && noOfMonths <= 36)
                        loan.OD25M_36M = loan.Prl_OD;
                    if (noOfMonths > 36)
                        loan.OD37M_Above = loan.Prl_OD;
                }
            }
            catch (Exception)
            {
                throw;
            }
            return loanList;
        }

        public async Task<List<rptTermDepositOutstanding>> GetTermDepositOutstandingFA(DateTime fromDate, DateTime toDate, string TDType, string brCode)
        {
            var end = toDate.Date.AddDays(1);
            var rows = await (from t in CSISContext.TermDeposit_Trn
                              join m in CSISContext.TermDeposit_Master on t.TD_Id equals m.TD_Id
                              join s in CSISContext.TermDeposit_Schemes on m.TDScheme_Id equals s.TDScheme_Id
                              join h in CSISContext.mem_master on m.Mem_Id equals h.mem_id
                              where t.BrCode == brCode && m.BrCode == brCode && s.BrCode == brCode && h.brcode == brCode
                                 && !m.TD_Delete && !t.TD_Delete && m.Voc_Status == "V" && t.Voc_Status == "V"
                                 && s.TDSchemeType == TDType && t.Trn_Date < end
                              group t by new { m.TD_Id, m.TD_No, m.DepositAmount, m.ValueDate, m.MaturityDate, m.RateOfInterest,
                                  m.TDScheme_Id, m.IsCompoundInterest, m.MaturityAmount, s.TDScheme_Name, m.Mem_Id,
                                  h.memberno, h.perno, h.membername, h.token_personno } into g
                              orderby g.Key.TDScheme_Id, g.Key.TD_No, g.Key.TD_Id
                              select new rptTermDepositOutstanding {
                                  TD_Id = g.Key.TD_Id, TD_No = g.Key.TD_No, DepositAmount = g.Key.DepositAmount,
                                  ValueDate = g.Key.ValueDate, MaturityDate = g.Key.MaturityDate, RateOfInterest = g.Key.RateOfInterest,
                                  TDScheme_Id = g.Key.TDScheme_Id, IsCompoundInterest = g.Key.IsCompoundInterest, MaturityAmount = g.Key.MaturityAmount,
                                  TDScheme_Name = g.Key.TDScheme_Name, Mem_Id = g.Key.Mem_Id, MemberNo = g.Key.memberno,
                                  PerNo = g.Key.perno, MemberName = g.Key.membername, Token_PersonNo = g.Key.token_personno,
                                  Deposit_OB = g.Sum(t => t.Trn_Date < fromDate ? t.DepositReceiptAmount - t.DepositPaidAmount : 0),
                                  Interest_OB = g.Sum(t => t.Trn_Date < fromDate ? t.InterestCalculatedAmount - t.InterestPaidAmount : 0),
                                  DepositReceiptAmount = g.Sum(t => t.Trn_Date >= fromDate ? t.DepositReceiptAmount : 0),
                                  DepositPaidAmount = g.Sum(t => t.Trn_Date >= fromDate ? t.DepositPaidAmount : 0),
                                  InterestCalculatedAmount = g.Sum(t => t.Trn_Date >= fromDate ? t.InterestCalculatedAmount : 0),
                                  LastPostingDate = g.Max(t => t.Trn_Date), InterestAppliedDate = g.Max(t => t.InterestAppliedDate),
                                  InterestPaidAmount = g.Sum(t => t.Trn_Date >= fromDate ? t.InterestPaidAmount : 0)
                              }).ToListAsync();
            foreach (var td in rows)
            {
                // TSIS carries opening interest for deposits outstanding at the start of the period.
                if (Math.Round(td.Deposit_OB, 2) == 0) td.Interest_OB = 0;
                var balance = td.Deposit_OB + td.DepositReceiptAmount - td.DepositPaidAmount;
                if (TDType == "F" && td.DepositPaidAmount > 0 && balance == 0 && td.LastPostingDate < td.MaturityDate)
                {
                    td.Interest_OB = 0;
                    td.InterestCalculatedAmount = td.InterestPaidAmount;
                }
                if (balance <= 0) continue;
                if (TDType == "F")
                {
                    var last = td.InterestAppliedDate ?? td.ValueDate;
                    var until = toDate.Date < td.MaturityDate ? toDate.Date : td.MaturityDate;
                    td.InterestCalculatedAmount += Utilities.Calculate_Interest(balance, td.RateOfInterest, Math.Max(0, (until.Date - last.Date).Days + 1));
                }
                else if (td.DepositAmount > 0 && td.RateOfInterest > 0)
                {
                    var instalments = (int)((td.Deposit_OB + td.DepositReceiptAmount) / td.DepositAmount);
                    td.InterestCalculatedAmount += Math.Max(0, Utilities.GetRDMaturityAmount(td.DepositAmount, instalments, td.RateOfInterest, td.IsCompoundInterest) - balance);
                }
            }
            return rows.Where(r => r.Deposit_OB != 0 || r.Interest_OB != 0 || r.DepositReceiptAmount != 0 || r.DepositPaidAmount != 0
                || r.InterestCalculatedAmount != 0 || r.InterestPaidAmount != 0).ToList();
        }

        public async Task<List<rptFADividend>> GetDividendFA(DateTime fromDate, DateTime toDate, int trnType, string brCode)
        {
            var end = toDate.Date.AddDays(1);
            var rows = await (from t in CSISContext.Mem_Trn
                              join m in CSISContext.mem_master on t.Mem_Id equals m.mem_id
                              where t.BrCode == brCode && m.brcode == brCode && !t.MemTrn_Delete && t.Voc_Status == "V"
                                 && t.Trn_Type == trnType && t.Trn_Date < end
                              group t by new { t.Mem_Id, m.memberno, m.perno, m.membername, m.token_personno } into g
                              orderby g.Key.memberno, g.Key.Mem_Id
                              select new rptFADividend {
                                  Mem_Id = g.Key.Mem_Id, MemberNo = g.Key.memberno, PerNo = g.Key.perno,
                                  MemberName = g.Key.membername, Token_PersonNo = g.Key.token_personno,
                                  Int_OB = g.Sum(t => t.Trn_Date < fromDate ? t.IntCalc_Amt - t.IntPaid_Amt : 0),
                                  IntCalc_Amt = g.Sum(t => t.Trn_Date >= fromDate ? t.IntCalc_Amt : 0),
                                  IntPaid_Amt = g.Sum(t => t.Trn_Date >= fromDate ? t.IntPaid_Amt : 0)
                              }).ToListAsync();
            foreach (var row in rows) row.Int_CB = row.Int_OB + row.IntCalc_Amt - row.IntPaid_Amt;
            return rows.Where(r => Math.Round(r.Int_OB, 2) != 0 || Math.Round(r.IntCalc_Amt, 2) != 0 || Math.Round(r.IntPaid_Amt, 2) != 0).ToList();
        }

        public async Task<List<rptFALedgerTrn>> GetLedgerOutstandingFA(DateTime fromDate, DateTime toDate, decimal yrId, int fnlId, string brCode)
        {
            var cash = await CSISContext.Map_General.Where(x => x.BrCode == brCode).Select(x => x.Cash_Led_Id).FirstAsync();
            var end = toDate.Date.AddDays(1);
            var movements = await (from v in CSISContext.Fin_Voucher
                                   join t in CSISContext.Fin_Voucher_Trn on v.Voc_Id equals t.Voc_Id
                                   where v.BrCode == brCode && t.BrCode == brCode && v.Yr_Id == yrId && t.Yr_Id == yrId
                                      && !v.Voc_Delete && !t.FinVocTr_Delete && v.Voc_Status == "V" && t.Voc_Status == "V" && v.Voc_Date < end
                                   group new { t, v } by t.Led_Id into g
                                   select new {
                                       Id = g.Key, Before = g.Sum(x => x.v.Voc_Date < fromDate ? x.t.Voc_Rpt - x.t.Voc_Pmt : 0),
                                       Receipts = g.Sum(x => x.v.Voc_Date >= fromDate ? x.t.Voc_Rpt : 0),
                                       Payments = g.Sum(x => x.v.Voc_Date >= fromDate ? x.t.Voc_Pmt : 0)
                                   }).ToDictionaryAsync(x => x.Id);
            var openings = await CSISContext.Fin_Ledger_Trn.Where(t => t.BrCode == brCode && t.Yr_Id == yrId && !t.LedgerTrn_Delete)
                .GroupBy(t => t.Led_Id).Select(g => new { Id = g.Key, Amount = g.Sum(t => t.OB_Amt) }).ToDictionaryAsync(x => x.Id, x => x.Amount);
            var ledgers = await (from l in CSISContext.Fin_Ledger
                                 join g in CSISContext.Fin_Ledger_Grp on l.Grp_Id equals g.Grp_Id
                                 join f in CSISContext.Fin_Ledger_Fnl on g.Fnl_Id equals f.Fnl_Id
                                 where l.BrCode == brCode && g.BrCode == brCode && !l.Led_Delete &&
                                    (fnlId == 5 || (fnlId == 0 ? l.Led_Id == cash : l.Led_Id != cash && f.Fnl_Id == fnlId))
                                 orderby f.Fnl_Id, g.Grp_SlNo, l.Led_SlNo, l.Led_Id
                                 select new rptFALedgerTrn {
                                     Led_Id = l.Led_Id, Led_Name = l.Led_Name, Led_SlNo = l.Led_SlNo,
                                     Grp_Name = g.Grp_Name, Grp_SlNo = g.Grp_SlNo, Fnl_Id = f.Fnl_Id, Fnl_Name = f.Fnl_Name
                                 }).ToListAsync();
            foreach (var ledger in ledgers)
            {
                var movement = movements.GetValueOrDefault(ledger.Led_Id);
                int sign = ledger.Led_Id != cash && ledger.Fnl_Id is 1 or 4 ? -1 : 1;
                ledger.OB_Amt = openings.GetValueOrDefault(ledger.Led_Id) + sign * (movement?.Before ?? 0);
                ledger.Tot_Rpt_Amt = movement?.Receipts ?? 0;
                ledger.Tot_Pmt_Amt = movement?.Payments ?? 0;
                ledger.CB_Amt = ledger.OB_Amt + sign * (ledger.Tot_Rpt_Amt - ledger.Tot_Pmt_Amt);
            }
            return ledgers.Where(l => l.OB_Amt != 0 || l.Tot_Rpt_Amt != 0 || l.Tot_Pmt_Amt != 0).ToList();
        }

        /// <summary>

        /// Interest paid and payable on fixed deposits (report 150), ported from TSIS GetFDInterestPaidAndPayable
        /// (the active query): a deposit is listed if it had a deposit balance before the period or any transaction
        /// in it. IntOB = interest booked and unpaid before the period; IntCalc/IntPaid DuringPeriod = booked / paid
        /// inside it. IntPayable is ECS's accrual since the last application, up to the to-date or maturity.
        /// </summary>
        public async Task<List<rptFAFDIntPaidPayable>> GetFDInterestPaidAndPayable(DateTime fromDate, DateTime toDate, string brCode)
        {
            DateTime periodFrom = fromDate.Date, periodEnd = toDate.Date.AddDays(1);
            var rows = await (from tt in CSISContext.TermDeposit_Trn
                              join tm in CSISContext.TermDeposit_Master on tt.TD_Id equals tm.TD_Id
                              join ts in CSISContext.TermDeposit_Schemes on tm.TDScheme_Id equals ts.TDScheme_Id
                              join mm in CSISContext.mem_master on tm.Mem_Id equals mm.mem_id
                              where !tt.TD_Delete && tt.Voc_Status == "V" && tt.Trn_Date < periodEnd
                                    && !tm.TD_Delete && tm.Voc_Status == "V" && ts.TDSchemeType == "F"
                                    && tt.BrCode == brCode && tm.BrCode == brCode && ts.BrCode == brCode && mm.brcode == brCode
                              group tt by new
                              {
                                  tm.TD_Id, tm.TD_No, mm.memberno, mm.membername, tm.TDH_Name, tm.DepositAmount, tm.ValueDate,
                                  tm.MaturityDate, tm.RateOfInterest, tm.PeriodInMonths, tm.PeriodInDays
                              } into g
                              select new
                              {
                                  g.Key,
                                  DepositBalanceBefore = g.Where(x => x.Trn_Date < periodFrom).Sum(x => x.DepositReceiptAmount)
                                                       - g.Where(x => x.Trn_Date < periodFrom).Sum(x => x.DepositPaidAmount),
                                  IntCalcBefore = g.Where(x => x.Trn_Date < periodFrom).Sum(x => x.InterestCalculatedAmount),
                                  IntPaidBefore = g.Where(x => x.Trn_Date < periodFrom).Sum(x => x.InterestPaidAmount),
                                  TrnsInPeriod = g.Count(x => x.Trn_Date >= periodFrom),
                                  IntCalcDuring = g.Where(x => x.Trn_Date >= periodFrom).Sum(x => x.InterestCalculatedAmount),
                                  IntPaidDuring = g.Where(x => x.Trn_Date >= periodFrom).Sum(x => x.InterestPaidAmount),
                                  DepositPaid = g.Sum(x => x.DepositPaidAmount),
                                  InterestAppliedDate = g.Max(x => x.InterestAppliedDate)
                              }).AsNoTracking().ToListAsync();

            var tdList = rows
                .Where(r => r.DepositBalanceBefore > 0 || r.TrnsInPeriod > 0)
                .Select(r => new rptFAFDIntPaidPayable
                {
                    Td_Id = r.Key.TD_Id,
                    TD_No = r.Key.TD_No,
                    MemberNo = r.Key.memberno,
                    MemberName = r.Key.membername,
                    TDH_Name = r.Key.TDH_Name,
                    DepositAmount = r.Key.DepositAmount,
                    ValueDate = r.Key.ValueDate,
                    MaturityDate = r.Key.MaturityDate,
                    RateOfInterest = r.Key.RateOfInterest,
                    PeriodInMonths = r.Key.PeriodInMonths,
                    PeriodInDays = r.Key.PeriodInDays,
                    InterestAppliedDate = r.InterestAppliedDate,
                    // the opening interest only counts for deposits still running before the period, as in TSIS
                    IntOB = r.DepositBalanceBefore > 0 ? r.IntCalcBefore - r.IntPaidBefore : 0,
                    IntPaidBeforePeriod = r.IntPaidBefore,
                    IntCalcDuringPeriod = r.IntCalcDuring,
                    IntPaidDuringPeriod = r.IntPaidDuring,
                    DepositPaidAmount = r.DepositPaid
                })
                .OrderBy(x => x.TD_No)
                .ToList();

            foreach (var td in tdList)
            {
                var lastApplied = td.InterestAppliedDate ?? td.ValueDate;
                var principal = td.DepositAmount - td.DepositPaidAmount;
                double accrual = 0;
                if (principal > 0)
                {
                    var until = toDate.Date > td.MaturityDate.Date ? td.MaturityDate.Date : periodEnd;
                    accrual = Utilities.Calculate_Interest(principal, td.RateOfInterest, (until - lastApplied.Date).Days);
                }
                else if (td.DepositPaidAmount > 0 && lastApplied < td.MaturityDate)
                    td.IntCalcDuringPeriod = td.IntPaidDuringPeriod;
                td.IntPayable = td.IntOB + td.IntCalcDuringPeriod - td.IntPaidDuringPeriod + accrual;
            }
            return tdList;
        }

        public async Task<List<rptFALoanOutstanding2>> GetLoanOutstandingForFA_HL_WithRceiptDates(DateTime fromDate, DateTime toDate, int loanType, string brCode)
        {
            List<rptFALoanOutstanding2> loanList = new List<rptFALoanOutstanding2>();
            DateTime? lastPrlCollDate = null;
            DateTime? lastIntCollDate = null;
            try
            {
                #region sql server query
       //         loanList = await CSISContext.Database.SqlQueryRaw<rptFALoanOutstanding2>(
       //                 @"With Dt1
       //                 AS
       //                 (
       //                     SELECT Loan_Trn.Loan_id, 
       //                     Loan_Master.Loan_No,
       //                     Loan_Master.Mem_Id,
       //                     Loan_Master.roi,
       //                     Loan_Master.San_date,
       //                     Mem_Master.memberNo,
       //                     Mem_Master.PerNo,
       //                     Mem_Master.memberName,
       //                     Mem_Master.Token_PersonNo,
       //                     Loan_Master.Loan_Type,
       //                     Loan_Master.Scheme_Id,
       //                     Loan_Schemes.Scheme_Name,
       //                     Sum(Loan_Trn.Disb_Amt)  - Sum(Loan_Trn.PrlColl_Amt) AS Prl_OS,
       //                     Sum(Loan_Trn.Disb_Amt)  - Sum(Loan_Trn.PrlColl_Amt) AS Prl_OB,
       //                     Sum(Loan_Trn.IntCalc_Amt)  - Sum(Loan_Trn.IntColl_Amt) AS Int_OB,
       //                     Sum(Loan_Trn.PICalc_Amt) - Sum(Loan_Trn.PIColl_Amt) AS PI_OB,
       //                     ISNULL(Sum(Loan_Trn.IODCalc_Amt) - Sum(Loan_Trn.IODColl_Amt),0) AS IOD_OB,
       //                     CAST(NULL AS datetime) AS LastPrlCollDate,
							//CAST(NULL AS datetime) As LastIntCollDate,
       //                     CAST(0 AS float) AS Prl_Sched,
       //                     Sum(Loan_Trn.Disb_Amt) AS Disb_Amt,
       //                     CAST(0 AS float) AS PrlPayment, 
       //                     CAST(0 AS float) AS PrlColl_Amt,
       //                     CAST(0 AS float) AS IntCalc_Amt,
       //                     CAST(0 AS float) AS IntColl_Amt,
       //                     CAST(0 AS float) AS PICalc_Amt,
       //                     CAST(0 AS float) AS PIColl_Amt,
       //                     CAST(0 AS float) AS IODCalc_Amt,
       //                     CAST(0 AS float) AS IODColl_Amt,
       //                     Sum(Loan_Trn.Prl_Sched) - Sum(Loan_Trn.PrlColl_Amt) AS Prl_OD,
       //                     CAST(0 AS float) AS Int_Bal,
       //                     CAST(0 AS float) AS PI_Bal,
       //                     CAST(0 AS float) AS IOD_Bal
       //                     From Loan_Trn INNER JOIN Loan_Master ON Loan_Trn.Loan_id = Loan_Master.Loan_id 
       //                     INNER JOIN Mem_Master ON Loan_Master.Mem_Id = Mem_Master.mem_Id 
       //                     INNER JOIN Loan_Schemes ON Loan_Master.Scheme_Id = Loan_Schemes.Scheme_Id 
       //                     WHERE Loan_Trn.TrnTr_Delete = 0 AND CAST(Loan_Trn.Trn_Date as date) <@fromDate
       //                     GROUP BY Loan_Trn.Loan_id,Loan_Master.Loan_Type,Loan_Master.Loan_No,Loan_Master.Mem_Id,Loan_Master.roi,Loan_Master.San_date,Mem_Master.memberNo,Mem_Master.PerNo,Mem_Master.memberName,Mem_Master.Token_PersonNo,Loan_Master.Scheme_Id,Loan_Schemes.Scheme_Name  
       //                     HAVING Loan_Master.Loan_Type = @loanType AND (Sum(Loan_Trn.Disb_Amt) - Sum(Loan_Trn.PrlColl_Amt) >0 
       //                     OR Sum(Loan_Trn.IntCalc_Amt) - Sum(Loan_Trn.IntColl_Amt) >0 
       //                     OR Sum(Loan_Trn.PICalc_Amt) - Sum(Loan_Trn.PIColl_Amt) >0 
       //                     OR Sum(Loan_Trn.IODCalc_Amt) - Sum(Loan_Trn.IODColl_Amt) >0)
       //                 UNION
       //                     SELECT Loan_Trn.Loan_id, 
       //                     Loan_Master.Loan_No,
       //                     Loan_Master.Mem_Id,
       //                     Loan_Master.roi,
       //                     Loan_Master.San_date,
       //                     Mem_Master.memberNo,
       //                     Mem_Master.PerNo,
       //                     Mem_Master.memberName,
       //                     Mem_Master.Token_PersonNo,
       //                     Loan_Master.Loan_Type,
       //                     Loan_Master.Scheme_Id,
       //                     Loan_Schemes.Scheme_Name,
       //                     Sum(Loan_Trn.Disb_Amt)  - Sum(Loan_Trn.PrlColl_Amt) AS Prl_OS,
       //                     CAST(0 as float) AS Prl_OB,
       //                     CAST(0 as float) AS Int_OB,
       //                     CAST(0 as float) AS PI_OB,
       //                     CAST(0 as float) AS IOD_OB,
       //                     CAST(NULL AS datetime) AS LastPrlCollDate,
							//CAST(NULL AS datetime) As LastIntCollDate,
       //                     Sum(Loan_Trn.Prl_Sched) AS Prl_Sched,
       //                     Sum(Loan_Trn.Disb_Amt) AS Disb_Amt, 
       //                     Sum(Loan_Trn.Disb_Amt) AS PrlPayment,
       //                     Sum(Loan_Trn.PrlColl_Amt) AS PrlColl_Amt,
       //                     Sum(Loan_Trn.IntCalc_Amt) AS IntCalc_Amt,
       //                     Sum(Loan_Trn.IntColl_Amt) AS IntColl_Amt,
       //                     Sum(Loan_Trn.PICalc_Amt) AS PICalc_Amt,
       //                     Sum(Loan_Trn.PIColl_Amt) AS PIColl_Amt,
       //                     ISNULL(Sum(Loan_Trn.IODCalc_Amt),0) AS IODCalc_Amt,
       //                     ISNULL(Sum(Loan_Trn.IODColl_Amt),0) AS IODColl_Amt,
       //                     Sum(Loan_Trn.Prl_Sched) - Sum(Loan_Trn.PrlColl_Amt) AS Prl_OD,
       //                     Sum(Loan_Trn.IntCalc_Amt) - Sum(Loan_Trn.IntColl_Amt) AS Int_Bal,
       //                     Sum(Loan_Trn.PICalc_Amt) - Sum(Loan_Trn.PIColl_Amt) AS PI_Bal,
       //                     ISNULL(Sum(Loan_Trn.IODCalc_Amt)  - Sum(Loan_Trn.IODColl_Amt),0) AS IOD_Bal
       //                     FROM Loan_Trn INNER JOIN Loan_Master ON Loan_Trn.Loan_id = Loan_Master.Loan_id 
       //                     INNER JOIN Mem_Master ON Loan_Master.Mem_Id = Mem_Master.mem_Id 
       //                     INNER JOIN Loan_Schemes ON Loan_Master.Scheme_Id = Loan_Schemes.Scheme_Id 
       //                     Where Loan_Trn.TrnTr_Delete = 0 AND CAST(Loan_Trn.Trn_Date as date) BETWEEN @fromDate AND @toDate AND Loan_Master.Loan_Type = @loanType 
       //                     GROUP BY Loan_Trn.Loan_id,Loan_Master.Loan_Type,Loan_Master.Loan_No,Loan_Master.Mem_Id,Loan_Master.roi,Loan_Master.San_date,Mem_Master.memberNo,Mem_Master.PerNo,Mem_Master.memberName,Mem_Master.Token_PersonNo,Loan_Master.Scheme_Id,Loan_Schemes.Scheme_Name
       //                 )
       //                 SELECT Loan_id, Loan_No,San_date,Mem_Id, roi,memberNo, PerNo, memberNo,memberName, Token_PersonNo, Scheme_Id, Scheme_Name, 
       //                     Sum(Prl_OS) AS Prl_OS, Sum(Prl_OB) AS Prl_OB, Sum(Int_OB) AS Int_OB, Sum(PI_OB) AS PI_OB, Sum(IOD_OB) AS IOD_OB, 
       //                     Max(LastPrlCollDate) AS LastPrlCollDate, Max(LastIntCollDate) AS LastIntCollDate,
       //                     Sum(Prl_Sched) AS Prl_Sched,
       //                     Sum(Disb_Amt) AS Disb_Amt, Sum(PrlPayment) AS PrlPayment, Sum(PrlColl_Amt) AS PrlColl_Amt, 
       //                     Sum(IntCalc_Amt) AS IntCalc_Amt, Sum(IntColl_Amt) AS IntColl_Amt , 
       //                     Sum(PICalc_Amt) AS PICalc_Amt, Sum(PIColl_Amt)AS PIColl_Amt,
       //                     Sum(IODCalc_Amt) AS IODCalc_Amt, Sum(IODColl_Amt)AS IODColl_Amt,
       //                     Sum(Prl_OD) AS Prl_OD,
       //                     Sum(Int_Bal) AS Int_Bal,
       //                     Sum(PI_Bal) AS PI_Bal,
       //                     Sum(IOD_Bal) AS IOD_Bal
       //                         FROM Dt1
       //                         GROUP BY Loan_id,Loan_Type,Loan_No,San_date,Mem_Id,roi,memberNo,PerNo,memberName,Token_PersonNo,Scheme_Id,Scheme_Name"
       //                 , new NpgsqlParameter("@fromDate", fromDate.ToString("yyyy-MM-dd"))
       //                 , new NpgsqlParameter("@toDate", toDate.ToString("yyyy-MM-dd"))
       //                 , new NpgsqlParameter("@loanType", loanType)).ToListAsync();
                #endregion

                #region postgresql query
                string query = @"WITH Dt1 AS(
                    SELECT
                        Loan_Trn.Loan_id,
                        Loan_Master.Loan_No,
                        Loan_Master.Mem_Id,
                        Loan_Master.roi,
                        Loan_Master.San_date,
                        Mem_Master.memberNo,
                        Mem_Master.PerNo,
                        Mem_Master.memberName,
                        Mem_Master.Token_PersonNo,
                        Loan_Master.Loan_Type,
                        Loan_Master.Scheme_Id,
                        Loan_Schemes.Scheme_Name,
                        SUM(Loan_Trn.Disb_Amt) - SUM(Loan_Trn.PrlColl_Amt) AS Prl_OS,
                        SUM(Loan_Trn.Disb_Amt) - SUM(Loan_Trn.PrlColl_Amt) AS Prl_OB,
                        SUM(Loan_Trn.IntCalc_Amt) - SUM(Loan_Trn.IntColl_Amt) AS Int_OB,
                        SUM(Loan_Trn.PICalc_Amt) - SUM(Loan_Trn.PIColl_Amt) AS PI_OB,
                        COALESCE(SUM(Loan_Trn.IODCalc_Amt) - SUM(Loan_Trn.IODColl_Amt), 0) AS IOD_OB,
                        CAST(NULL AS TIMESTAMP) AS LastPrlCollDate,
                        CAST(NULL AS TIMESTAMP) AS LastIntCollDate,
                        0::DOUBLE PRECISION AS Prl_Sched,
                        SUM(Loan_Trn.Disb_Amt) AS Disb_Amt,
                        0::DOUBLE PRECISION AS PrlPayment,
                        0::DOUBLE PRECISION AS PrlColl_Amt,
                        0::DOUBLE PRECISION AS IntCalc_Amt,
                        0::DOUBLE PRECISION AS IntColl_Amt,
                        0::DOUBLE PRECISION AS PICalc_Amt,
                        0::DOUBLE PRECISION AS PIColl_Amt,
                        0::DOUBLE PRECISION AS IODCalc_Amt,
                        0::DOUBLE PRECISION AS IODColl_Amt,
                        SUM(Loan_Trn.Prl_Sched) - SUM(Loan_Trn.PrlColl_Amt) AS Prl_OD,
                        0::DOUBLE PRECISION AS Int_Bal,
                        0::DOUBLE PRECISION AS PI_Bal,
                        0::DOUBLE PRECISION AS IOD_Bal
                    FROM Loan_Trn
                    INNER JOIN Loan_Master ON Loan_Trn.Loan_id = Loan_Master.Loan_id
                    INNER JOIN Mem_Master ON Loan_Master.Mem_Id = Mem_Master.mem_Id
                    INNER JOIN Loan_Schemes ON Loan_Master.Scheme_Id = Loan_Schemes.Scheme_Id
                    WHERE Loan_Master.loan_delete = FALSE AND Loan_Master.brcode = @brCode AND Loan_Master.voc_status = 'V'
                    AND Loan_Trn.TrnTr_Delete = false AND Loan_Trn.Trn_Date::DATE < @fromDate
                    AND Loan_Trn.BrCode = @brCode AND Loan_Trn.voc_status = 'V'
                    AND Mem_Master.brcode = @brCode
                    AND Loan_Schemes.brcode = @brCode
                    GROUP BY
                        Loan_Trn.Loan_id, Loan_Master.Loan_Type, Loan_Master.Loan_No,
                        Loan_Master.Mem_Id, Loan_Master.roi, Loan_Master.San_date,
                        Mem_Master.memberNo, Mem_Master.PerNo, Mem_Master.memberName,
                        Mem_Master.Token_PersonNo, Loan_Master.Scheme_Id, Loan_Schemes.Scheme_Name
                    HAVING
                        Loan_Master.Loan_Type = @loanType AND(
                            SUM(Loan_Trn.Disb_Amt) - SUM(Loan_Trn.PrlColl_Amt) > 0 OR
                            SUM(Loan_Trn.IntCalc_Amt) - SUM(Loan_Trn.IntColl_Amt) > 0 OR
                            SUM(Loan_Trn.PICalc_Amt) - SUM(Loan_Trn.PIColl_Amt) > 0 OR
                            SUM(Loan_Trn.IODCalc_Amt) - SUM(Loan_Trn.IODColl_Amt) > 0
                        )

                    UNION

                    SELECT
                        Loan_Trn.Loan_id,
                        Loan_Master.Loan_No,
                        Loan_Master.Mem_Id,
                        Loan_Master.roi,
                        Loan_Master.San_date,
                        Mem_Master.memberNo,
                        Mem_Master.PerNo,
                        Mem_Master.memberName,
                        Mem_Master.Token_PersonNo,
                        Loan_Master.Loan_Type,
                        Loan_Master.Scheme_Id,
                        Loan_Schemes.Scheme_Name,
                        SUM(Loan_Trn.Disb_Amt) - SUM(Loan_Trn.PrlColl_Amt) AS Prl_OS,
                        0::DOUBLE PRECISION AS Prl_OB,
                        0::DOUBLE PRECISION AS Int_OB,
                        0::DOUBLE PRECISION AS PI_OB,
                        0::DOUBLE PRECISION AS IOD_OB,
                        CAST(NULL AS TIMESTAMP) AS LastPrlCollDate,
                        CAST(NULL AS TIMESTAMP) AS LastIntCollDate,
                        SUM(Loan_Trn.Prl_Sched) AS Prl_Sched,
                        SUM(Loan_Trn.Disb_Amt) AS Disb_Amt,
                        SUM(Loan_Trn.Disb_Amt) AS PrlPayment,
                        SUM(Loan_Trn.PrlColl_Amt) AS PrlColl_Amt,
                        SUM(Loan_Trn.IntCalc_Amt) AS IntCalc_Amt,
                        SUM(Loan_Trn.IntColl_Amt) AS IntColl_Amt,
                        SUM(Loan_Trn.PICalc_Amt) AS PICalc_Amt,
                        SUM(Loan_Trn.PIColl_Amt) AS PIColl_Amt,
                        COALESCE(SUM(Loan_Trn.IODCalc_Amt), 0) AS IODCalc_Amt,
                        COALESCE(SUM(Loan_Trn.IODColl_Amt), 0) AS IODColl_Amt,
                        SUM(Loan_Trn.Prl_Sched) - SUM(Loan_Trn.PrlColl_Amt) AS Prl_OD,
                        SUM(Loan_Trn.IntCalc_Amt) - SUM(Loan_Trn.IntColl_Amt) AS Int_Bal,
                        SUM(Loan_Trn.PICalc_Amt) - SUM(Loan_Trn.PIColl_Amt) AS PI_Bal,
                        COALESCE(SUM(Loan_Trn.IODCalc_Amt) - SUM(Loan_Trn.IODColl_Amt), 0) AS IOD_Bal
                    FROM Loan_Trn
                    INNER JOIN Loan_Master ON Loan_Trn.Loan_id = Loan_Master.Loan_id
                    INNER JOIN Mem_Master ON Loan_Master.Mem_Id = Mem_Master.mem_Id
                    INNER JOIN Loan_Schemes ON Loan_Master.Scheme_Id = Loan_Schemes.Scheme_Id
                    WHERE Loan_Trn.TrnTr_Delete = FALSE
                      AND Loan_Trn.Trn_Date::DATE BETWEEN @fromDate AND @toDate AND Loan_Trn.voc_status ='V'
                      AND Loan_Master.Loan_Type = @loanType 
                      AND Loan_Master.BrCode = @brCode  AND Loan_Master.voc_status ='V'
                      AND Loan_Schemes.brcode = @brCode
                    GROUP BY
                        Loan_Trn.Loan_id, Loan_Master.Loan_Type, Loan_Master.Loan_No,
                        Loan_Master.Mem_Id, Loan_Master.roi, Loan_Master.San_date,
                        Mem_Master.memberNo, Mem_Master.PerNo, Mem_Master.memberName,
                        Mem_Master.Token_PersonNo, Loan_Master.Scheme_Id, Loan_Schemes.Scheme_Name
                )

                SELECT
                    Loan_id, Loan_No, San_date, Mem_Id, roi, memberNo, PerNo, memberName, Token_PersonNo,
                    Scheme_Id, Scheme_Name,
                    SUM(Prl_OS) AS Prl_OS,
                    SUM(Prl_OB) AS Prl_OB,
                    SUM(Int_OB) AS Int_OB,
                    SUM(PI_OB) AS PI_OB,
                    SUM(IOD_OB) AS IOD_OB,
                    MAX(LastPrlCollDate) AS LastPrlCollDate,
                    MAX(LastIntCollDate) AS LastIntCollDate,
                    SUM(Prl_Sched) AS Prl_Sched,
                    SUM(Disb_Amt) AS Disb_Amt,
                    SUM(PrlPayment) AS PrlPayment,
                    SUM(PrlColl_Amt) AS PrlColl_Amt,
                    SUM(IntCalc_Amt) AS IntCalc_Amt,
                    SUM(IntColl_Amt) AS IntColl_Amt,
                    SUM(PICalc_Amt) AS PICalc_Amt,
                    SUM(PIColl_Amt) AS PIColl_Amt,
                    SUM(IODCalc_Amt) AS IODCalc_Amt,
                    SUM(IODColl_Amt) AS IODColl_Amt,
                    SUM(Prl_OD) AS Prl_OD,
                    SUM(Int_Bal) AS Int_Bal,
                    SUM(PI_Bal) AS PI_Bal,
                    SUM(IOD_Bal) AS IOD_Bal
                FROM Dt1
                GROUP BY
                    Loan_id, Loan_Type, Loan_No, San_date, Mem_Id, roi, memberNo,
                    PerNo, memberName, Token_PersonNo, Scheme_Id, Scheme_Name";

                loanList = await CSISContext.Database
                    .SqlQueryRaw<rptFALoanOutstanding2>(query,
                        new NpgsqlParameter("@fromDate", fromDate.ToString("yyyy-MM-dd")),
                        new NpgsqlParameter("@toDate", toDate.ToString("yyyy-MM-dd")),
                        new NpgsqlParameter("@loanType", loanType),
                       new NpgsqlParameter ("@brCode",brCode ))
                    .ToListAsync();

                #endregion 

                //loanList = loanList.Where(x => x.Loan_Id == 2098).ToList();

                foreach (var os in loanList)
                {
                    //os.Prl_OS = os.Prl_OB +  os.Disb_Amt - os.PrlColl_Amt;
                    os.PI_Bal = os.PI_OB + os.PICalc_Amt - os.PIColl_Amt;
                    os.IOD_Bal = os.IOD_OB + os.IODCalc_Amt - os.IODColl_Amt;
                    if (os.Prl_OD < 0) os.Prl_OD = 0;
                    if (os.Int_Bal < 0) os.Int_Bal = 0;
                    if (os.PI_Bal < 0) os.PI_Bal = 0;
                    if (os.IOD_Bal < 0) os.IOD_Bal = 0;
                    if (os.Int_OB < 0) os.Int_OB = 0;
                    if (os.PI_OB < 0) os.PI_OB = 0;
                    if (os.IOD_OB < 0) os.IOD_OB = 0;
                    lastPrlCollDate = CSISContext.Database.SqlQueryRaw<DateTime?>(
                        @"select Max(trn_Date) AS LastPrlCollDate  from loan_trn where loan_Id = @loanId and TrnTr_Delete = 0 and PrlColl_Amt >0 and Trn_Date <=@toDate"
                        , new NpgsqlParameter("@loanId", os.Loan_Id)
                        , new NpgsqlParameter("@toDate", toDate.ToString("yyyy-MM-dd"))).FirstOrDefault();
                    os.LastPrlCollDate = lastPrlCollDate;
                    lastIntCollDate = CSISContext.Database.SqlQueryRaw<DateTime?>(
                        @"select Max(trn_Date) AS LastPrlCollDate  from loan_trn where loan_Id = @loanId and TrnTr_Delete = 0 and IntColl_Amt >0 and Trn_Date <=@toDate"
                        , new NpgsqlParameter("@loanId", os.Loan_Id)
                        , new NpgsqlParameter("@toDate", toDate.ToString("yyyy-MM-dd"))).FirstOrDefault();
                    os.LastIntCollDate = lastIntCollDate;
                }

                /// get prl, int,iod and pi overdue upto 1st of todate.(i.e., todate = 31-03-2021 then get overdue upto 01-03-2021
                DateTime LastDueDate = new DateTime(toDate.Year, toDate.Month, 1);
            }
            catch (Exception)
            {
                throw;
            }
            return loanList;
        }

        public async Task<List<rptFAShareCapitalDevidend>> GetFAShareCapitalDividend(DateTime fromDate, DateTime todate, string brCode)
        {
            List<rptFAShareCapitalDevidend> scDividendList = new List<rptFAShareCapitalDevidend>();
            try
            {
                #region sql server query
                //      scDividendList = await CSISContext.Database.SqlQueryRaw<rptFAShareCapitalDevidend>(
                //              @"With Db1
                //              AS
                //              (
                //              SELECT Mem_Trn.Mem_Id, 
                //                  CAST(Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) AS float) AS Amt_OB,
                //CAST(Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) AS float) AS Int_OB,
                //                  CAST(0 as float)  AS Rpt_Amt,
                //                  CAST(0 as float)  AS Pmt_Amt,
                //CAST(0 as float) AS IntCalc_Amt,
                //CAST(0 as float) AS IntPaid_Amt
                //                  FROM Mem_Trn 
                //                  WHERE Mem_Trn.MemTrn_Delete = 0 And Mem_Trn.Trn_Date < @fromDate And Mem_Trn.Trn_Type = 3
                //                  GROUP BY Mem_Trn.Mem_Id 
                //                  HAVING (Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) >0  or Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) >0)
                //              UNION
                //              SELECT Mem_Trn.Mem_Id, 
                //                  CAST(0 as float) AS Amt_OB,
                //CAST(0 as float) AS Int_OB,
                //                  Sum(Mem_Trn.Rpt_Amt) AS Rpt_Amt, 
                //                  Sum(Mem_Trn.Pmt_Amt) AS Pmt_Amt,
                //CAST(Sum(Mem_Trn.IntCalc_Amt) as float) AS IntCalc_Amt, 
                //CAST(Sum(Mem_Trn.IntPaid_Amt) as float) AS IntPaid_Amt 
                //                  FROM Mem_Trn INNER  JOIN Mem_Master ON Mem_Trn.Mem_Id = Mem_Master.mem_Id 
                //                  INNER JOIN Fin_Ledger ON Mem_Trn.Led_Id = Fin_Ledger.Led_Id 
                //                  WHERE Mem_Trn.MemTrn_Delete = 0 And Mem_Trn.Trn_Date BETWEEN @fromDate AND @toDate And Mem_Trn.Trn_Type = 3
                //                  GROUP BY Mem_Trn.Mem_Id, Mem_Master.memberNo, Mem_Master.PerNo, Mem_Master.memberName, Mem_Trn.Trn_Type,Mem_Trn.Led_Id,Fin_Ledger.Led_Name 
                //                  HAVING  Sum(Mem_Trn.Rpt_Amt) >0 OR Sum(Mem_Trn.Pmt_Amt) >0 OR Sum(Mem_Trn.IntCalc_Amt) >0 OR Sum(Mem_Trn.IntPaid_Amt) >0
                //              )
                //              SELECT Db1.Mem_Id,memberNo, PerNo, memberName, Sum(Amt_OB) AS Amt_OB, Sum(Int_OB) AS Int_OB, Sum(Rpt_Amt) AS Rpt_Amt, Sum(Pmt_Amt) AS Pmt_Amt, Sum(IntCalc_Amt) AS IntCalc_Amt, Sum(IntPaid_Amt) AS IntPaid_Amt  FROM Db1 
                //              INNER  JOIN Mem_Master ON Db1.Mem_Id = Mem_Master.mem_Id
                //              GROUP BY Db1.Mem_Id, memberNo, PerNo, memberName 
                //              order by memberNo "
                //              , new NpgsqlParameter("@fromDate", fromDate)
                //              , new NpgsqlParameter("@toDate", todate)).ToListAsync();
                #endregion

                #region postgresql query
                scDividendList = await CSISContext.Database.SqlQueryRaw<rptFAShareCapitalDevidend>(
                        @"With Db1
                        AS
                        (
                        SELECT Mem_Trn.Mem_Id, 
                            Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) :: DOUBLE PRECISION AS Amt_OB,
						    Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) ::DOUBLE PRECISION AS Int_OB,
                            0 ::DOUBLE PRECISION AS Rpt_Amt,
                            0 ::DOUBLE PRECISION AS Pmt_Amt,
						    0 ::DOUBLE PRECISION AS IntCalc_Amt,
						    0 ::DOUBLE PRECISION AS IntPaid_Amt
                            FROM Mem_Trn 
                            WHERE Mem_Trn.MemTrn_Delete = false And Mem_Trn.Trn_Date < @fromDate And Mem_Trn.Trn_Type = 3
                            AND Mem_Trn.BrCode = @brCode and Mem_Trn.voc_status = 'V'
                            GROUP BY Mem_Trn.Mem_Id 
                            HAVING (Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) >0  or Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) >0)
                        UNION
                        SELECT Mem_Trn.Mem_Id, 
                            0 ::DOUBLE PRECISION AS Amt_OB,
						    0 ::DOUBLE PRECISION AS Int_OB,
                            Sum(Mem_Trn.Rpt_Amt) AS Rpt_Amt, 
                            Sum(Mem_Trn.Pmt_Amt) AS Pmt_Amt,
						    Sum(Mem_Trn.IntCalc_Amt) :: DOUBLE PRECISION AS IntCalc_Amt, 
						    Sum(Mem_Trn.IntPaid_Amt) :: DOUBLE PRECISION AS IntPaid_Amt 
                            FROM Mem_Trn INNER  JOIN Mem_Master ON Mem_Trn.Mem_Id = Mem_Master.mem_Id 
                            INNER JOIN Fin_Ledger ON Mem_Trn.Led_Id = Fin_Ledger.Led_Id 
                            WHERE Mem_Trn.MemTrn_Delete = false 
                            And Mem_Trn.Trn_Date BETWEEN @fromDate AND @toDate And Mem_Trn.Trn_Type = 3
                            AND Mem_Trn.BrCode = @brCode AND Mem_Trn.voc_status = 'V'
                            GROUP BY Mem_Trn.Mem_Id, Mem_Master.memberNo, Mem_Master.PerNo, Mem_Master.memberName, Mem_Trn.Trn_Type,Mem_Trn.Led_Id,Fin_Ledger.Led_Name 
                            HAVING  Sum(Mem_Trn.Rpt_Amt) >0 OR Sum(Mem_Trn.Pmt_Amt) >0 OR Sum(Mem_Trn.IntCalc_Amt) >0 OR Sum(Mem_Trn.IntPaid_Amt) >0
                        )
                        SELECT Db1.Mem_Id,memberNo, PerNo, memberName, Sum(Amt_OB) AS Amt_OB, Sum(Int_OB) AS Int_OB, Sum(Rpt_Amt) AS Rpt_Amt, Sum(Pmt_Amt) AS Pmt_Amt, Sum(IntCalc_Amt) AS IntCalc_Amt, Sum(IntPaid_Amt) AS IntPaid_Amt  FROM Db1 
                        INNER  JOIN Mem_Master ON Db1.Mem_Id = Mem_Master.mem_Id
                        GROUP BY Db1.Mem_Id, memberNo, PerNo, memberName 
                        order by memberNo "
                        , new NpgsqlParameter("@fromDate", fromDate)
                        , new NpgsqlParameter("@toDate", todate)
                        , new NpgsqlParameter ("@brCode",brCode)).ToListAsync();
                #endregion 

                foreach (var scDividend in scDividendList)
                {
                    scDividend.Total_Amt = scDividend.Amt_OB + scDividend.Rpt_Amt;
                    scDividend.Amt_CB = scDividend.Amt_OB + scDividend.Rpt_Amt - scDividend.Pmt_Amt;
                    scDividend.Int_CB = scDividend.Int_OB + scDividend.IntCalc_Amt - scDividend.IntPaid_Amt;
                }
            }
            catch (Exception)
            {
                throw;
            }
            return scDividendList;
        }

        public async Task<List<rptMemberSBAcTrn>> GetSBAccountTrn(DateTime fromDate, DateTime toDate, string brCode)
        {
            List<rptMemberSBAcTrn> sbList = new List<rptMemberSBAcTrn>();
            try
            {
                #region sql server query
                //          sbList = await CSISContext.Database.SqlQueryRaw<rptMemberSBAcTrn>(
                //                  @"With Db1
                //                  AS
                //                  (
                //                  SELECT Mem_Trn.Mem_Id, 
                //	Mem_Trn.Acc_Id,
                //                      CAST(Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) AS float) AS Amt_OB,
                //    CAST(Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) AS float) AS Int_OB,
                //                      CAST(0 as float)  AS Rpt_Amt,
                //                      CAST(0 as float)  AS Pmt_Amt,
                //    CAST(0 as float) AS IntCalc_Amt,
                //    CAST(0 as float) AS IntPaid_Amt,
                //	CAST(0 as float) AS Amt_CB,
                //	CAST(0 as float) AS Int_CB
                //                      FROM Mem_Trn 
                //                      WHERE Mem_Trn.MemTrn_Delete = 0 And Mem_Trn.Trn_Date < @fromDate And Mem_Trn.Trn_Type = 7
                //                      GROUP BY Mem_Trn.Mem_Id ,Mem_Trn.Acc_Id
                //                      HAVING (Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) >0  or Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) >0)
                //                  UNION
                //                  SELECT Mem_Trn.Mem_Id, 
                //	Mem_Trn.Acc_Id,
                //                      CAST(0 as float) AS Amt_OB,
                //    CAST(0 as float) AS Int_OB,
                //                      Sum(Mem_Trn.Rpt_Amt) AS Rpt_Amt, 
                //                      Sum(Mem_Trn.Pmt_Amt) AS Pmt_Amt,
                //    CAST(Sum(Mem_Trn.IntCalc_Amt) as float) AS IntCalc_Amt, 
                //    CAST(Sum(Mem_Trn.IntPaid_Amt) as float) AS IntPaid_Amt,
                //	CAST(0 as float) AS Amt_CB,
                //	CAST(0 as float) AS Int_CB
                //                      FROM Mem_Trn 
                //                      WHERE Mem_Trn.MemTrn_Delete = 0 And Mem_Trn.Trn_Date BETWEEN @fromDate AND @toDate And Mem_Trn.Trn_Type = 7
                //                      GROUP BY Mem_Trn.Mem_Id,Mem_Trn.Acc_Id
                //                      HAVING  (Sum(Mem_Trn.Rpt_Amt) >0 OR Sum(Mem_Trn.Pmt_Amt) >0 OR Sum(Mem_Trn.IntCalc_Amt) >0 OR Sum(Mem_Trn.IntPaid_Amt) >0)
                //                  )
                //                  SELECT Db1.Mem_Id,Db1.Acc_Id,memberNo, PerNo, memberName, Acc_No, Sum(Amt_OB) AS Amt_OB, Sum(Int_OB) AS Int_OB, Sum(Rpt_Amt) AS Rpt_Amt, Sum(Pmt_Amt) AS Pmt_Amt, Sum(IntCalc_Amt) AS IntCalc_Amt, Sum(IntPaid_Amt) AS IntPaid_Amt,
                //Sum(Int_CB) AS Int_CB, Sum(Amt_CB) AS Amt_CB  
                //FROM Db1 
                //                  INNER  JOIN Mem_Master ON Db1.Mem_Id = Mem_Master.mem_Id
                //INNER JOIN SBCA_Master ON Db1.Acc_Id =  SBCA_Master.Acc_Id 
                //                  GROUP BY Db1.Mem_Id,Db1.Acc_Id, memberNo, PerNo, memberName ,Acc_No
                //                  order by Acc_No"
                //                  , new NpgsqlParameter("@fromDate", fromDate)
                //                  , new NpgsqlParameter("@toDate", toDate)).ToListAsync();
                #endregion

                #region postgresql query
                sbList = await CSISContext.Database.SqlQueryRaw<rptMemberSBAcTrn>(
                        @"With Db1
                        AS
                        (
                        SELECT Mem_Trn.Mem_Id, 
							Mem_Trn.Acc_Id,
                            Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) :: DOUBLE PRECISION AS Amt_OB,
						    Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) :: DOUBLE PRECISION AS Int_OB,
                            0 :: DOUBLE PRECISION  AS Rpt_Amt,
                            0 :: DOUBLE PRECISION  AS Pmt_Amt,
						    0 :: DOUBLE PRECISION AS IntCalc_Amt,
						    0 :: DOUBLE PRECISION AS IntPaid_Amt,
							0 :: DOUBLE PRECISION AS Amt_CB,
							0 :: DOUBLE PRECISION  AS Int_CB
                            FROM Mem_Trn 
                            WHERE Mem_Trn.MemTrn_Delete = FALSE And Mem_Trn.Trn_Date < @fromDate And Mem_Trn.Trn_Type = 7
                            AND Mem_Trn.BrCode = @brCode AND Mem_Trn.voc_status = 'V'
                            GROUP BY Mem_Trn.Mem_Id ,Mem_Trn.Acc_Id
                            HAVING (Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) >0  or Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) >0)
                        UNION
                        SELECT Mem_Trn.Mem_Id, 
							Mem_Trn.Acc_Id,
                            0 :: DOUBLE PRECISION AS Amt_OB,
						    0 :: DOUBLE PRECISION AS Int_OB,
                            Sum(Mem_Trn.Rpt_Amt) AS Rpt_Amt, 
                            Sum(Mem_Trn.Pmt_Amt) AS Pmt_Amt,
						    Sum(Mem_Trn.IntCalc_Amt) :: DOUBLE PRECISION AS IntCalc_Amt, 
						    Sum(Mem_Trn.IntPaid_Amt) :: DOUBLE PRECISION AS IntPaid_Amt,
							0 :: DOUBLE PRECISION AS Amt_CB,
							0 :: DOUBLE PRECISION AS Int_CB
                            FROM Mem_Trn 
                            WHERE Mem_Trn.MemTrn_Delete = false And Mem_Trn.Trn_Date BETWEEN @fromDate AND @toDate And Mem_Trn.Trn_Type = 7
                            AND  Mem_Trn.BrCode = @brCode AND Mem_Trn.voc_status = 'V'
                            GROUP BY Mem_Trn.Mem_Id,Mem_Trn.Acc_Id
                            HAVING  (Sum(Mem_Trn.Rpt_Amt) >0 OR Sum(Mem_Trn.Pmt_Amt) >0 OR Sum(Mem_Trn.IntCalc_Amt) >0 OR Sum(Mem_Trn.IntPaid_Amt) >0)
                        )
                        SELECT Db1.Mem_Id,Db1.Acc_Id,memberNo, PerNo, memberName, Acc_No, Sum(Amt_OB) AS Amt_OB, Sum(Int_OB) AS Int_OB, Sum(Rpt_Amt) AS Rpt_Amt, Sum(Pmt_Amt) AS Pmt_Amt, Sum(IntCalc_Amt) AS IntCalc_Amt, Sum(IntPaid_Amt) AS IntPaid_Amt,
						Sum(Int_CB) AS Int_CB, Sum(Amt_CB) AS Amt_CB  
						FROM Db1 
                        INNER  JOIN Mem_Master ON Db1.Mem_Id = Mem_Master.mem_Id
						INNER JOIN SBCA_Master ON Db1.Acc_Id =  SBCA_Master.Acc_Id 
                        GROUP BY Db1.Mem_Id,Db1.Acc_Id, memberNo, PerNo, memberName ,Acc_No
                        order by Acc_No"
                        , new NpgsqlParameter("@fromDate", fromDate)
                        , new NpgsqlParameter("@toDate", toDate)
                        , new NpgsqlParameter("@brCode",brCode )).ToListAsync();
                #endregion 

                foreach (var item in sbList)
                {
                    item.Amt_CB = item.Amt_OB + item.Rpt_Amt - item.Pmt_Amt;
                    item.Total_Amt = item.Amt_OB + item.Rpt_Amt;
                    item.Int_OB = item.Int_OB + item.IntCalc_Amt - item.IntPaid_Amt;
                }
            }
            catch (Exception)
            {
                throw;
            }
            return sbList;
        }
    }
}
