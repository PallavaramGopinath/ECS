using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class ReportsLoanRepository : Repository<Reports_Master>, IReportsLoanRepository
    {
        //private IMemTrnRepository _memTrnRepository;
        public CSISContext CSISContext => (CSISContext)Context;
        public ReportsLoanRepository(CSISContext context ) : base(context)
        {
        }

        /// <summary>
        /// Loan ledger (report 16; also the staff loan ledger), ported from TSIS GetLoanLedgerList_HSIS +
        /// GetLoanLedgerBalances: one opening row (Trn_Status "A") per loan for everything before the period,
        /// then every transaction in it, with running balances. Principal overdue uses Prl_Dem (the ECS rule;
        /// migrated TSIS demand rows carry the same value in Prl_Sched). BrCode on every alias; only 'V' rows.
        /// </summary>
        public async Task<List<rptLoanLedger>> GetLoanLedger(List<decimal> loanIdList, DateTime fromDate, DateTime toDate, string brCode)
        {
            var ids = loanIdList.Distinct().ToList();
            if (ids.Count == 0) return new List<rptLoanLedger>();
            DateTime periodFrom = fromDate.Date, periodEnd = toDate.Date.AddDays(1);

            var trns = await (from t in CSISContext.Loan_Trn
                              where ids.Contains(t.Loan_Id) && !t.TrnTr_Delete && t.Voc_Status == "V"
                                    && t.Trn_Date < periodEnd && t.BrCode == brCode
                              select t).AsNoTracking().ToListAsync();

            var headers = await (from lm in CSISContext.Loan_Master
                                 join ls in CSISContext.Loan_Schemes on lm.Scheme_Id equals ls.Scheme_Id
                                 join mm in CSISContext.mem_master on lm.Mem_Id equals mm.mem_id
                                 join sro in CSISContext.Refer_Data.Where(r => r.BrCode == brCode) on lm.Mort_Sro equals sro.ReferId into sroJoin
                                 from sro in sroJoin.DefaultIfEmpty()
                                 where ids.Contains(lm.Loan_Id) && !lm.Loan_Delete && lm.Voc_Status == "V" && lm.BrCode == brCode && ls.BrCode == brCode && mm.brcode == brCode
                                 select new rptLoanLedger
                                 {
                                     Loan_Id = lm.Loan_Id,
                                     Mem_Id = lm.Mem_Id,
                                     Loan_No = lm.Loan_No,
                                     App_No = lm.App_No,
                                     Res_No = lm.Res_No,
                                     Res_Date = lm.Res_Date,
                                     San_Amt = lm.San_Amt,
                                     Prl_Prd = lm.Prl_Prd,
                                     Int_Prd = lm.Int_Prd,
                                     Reim_LNo = lm.Reim_LNo,
                                     Reim_DvNo = lm.Reim_DvNo,
                                     Mort_SlNo = lm.Mort_SlNo,
                                     Roi = lm.Roi,
                                     Pi = lm.Pi,
                                     Inst_Amt = lm.Inst_Amt,
                                     Scheme_Name = ls.Scheme_Name,
                                     SRO_Name = sro.ReferName,
                                     MemberNo = mm.memberno,
                                     PerNo = mm.perno,
                                     MemberName = mm.membername,
                                     Token_PersonNo = mm.token_personno,
                                     MobileNo = mm.mobileno,
                                     PANNo = mm.panno,
                                     AadharNo = mm.aadharno,
                                     SmartCardNo = mm.smartcardno,
                                     Address = (mm.peradd1 ?? "") + " " + (mm.peradd2 ?? "") + " " + (mm.peradd3 ?? "") + " " + (mm.perpin ?? "")
                                 }).AsNoTracking().ToListAsync();

            var result = new List<rptLoanLedger>();
            foreach (var h in headers.OrderBy(h => h.Loan_No))
            {
                var rows = trns.Where(t => t.Loan_Id == h.Loan_Id).ToList();
                var before = rows.Where(t => t.Trn_Date < periodFrom).ToList();
                var lines = new List<rptLoanLedger>();
                if (before.Count > 0)
                {
                    var ob = Line(h, null);
                    ob.Trn_Status = "A";
                    ob.Trn_Date = before.Max(t => t.Trn_Date);
                    ob.Trn_Id = before.Max(t => t.Trn_Id);
                    ob.Trn_SlNo = before.Max(t => t.Trn_SlNo);
                    ob.Prl_OS = before.Sum(t => t.Disb_Amt - t.PrlColl_Amt);
                    ob.Prl_OD = before.Sum(t => t.Prl_Dem - t.PrlColl_Amt);
                    ob.Int_Bal = before.Sum(t => t.IntCalc_Amt - t.IntColl_Amt);
                    ob.IOD_Bal = before.Sum(t => t.IODCalc_Amt - t.IODColl_Amt);
                    ob.PI_Bal = before.Sum(t => t.PICalc_Amt - t.PIColl_Amt);
                    lines.Add(ob);
                }
                lines.AddRange(rows.Where(t => t.Trn_Date >= periodFrom)
                                   .OrderBy(t => t.Trn_Date).ThenBy(t => t.Trn_Status).ThenBy(t => t.Trn_SlNo)
                                   .Select(t => Line(h, t)));

                // running balances: the opening row seeds them, each transaction moves them
                double prlOs = 0, prlOd = 0, intBal = 0, iodBal = 0, piBal = 0;
                foreach (var l in lines)
                {
                    prlOs += l.Prl_OS + l.Disb_Amt - l.PrlColl_Amt;
                    prlOd += l.Prl_OD + l.Prl_Dem - l.PrlColl_Amt;
                    intBal += l.Int_Bal + l.IntCalc_Amt - l.IntColl_Amt;
                    iodBal += l.IOD_Bal + l.IODCalc_Amt - l.IODColl_Amt;
                    piBal += l.PI_Bal + l.PICalc_Amt - l.PIColl_Amt;
                    (l.Prl_OS, l.Prl_OD, l.Int_Bal, l.IOD_Bal, l.PI_Bal) = (prlOs, prlOd, intBal, iodBal, piBal);
                }
                result.AddRange(lines);
            }
            return result;
        }

        public async Task<List<DtoLoanNo>> GetMemberLoansAsync(decimal memId, int loanType, string brCode)
        {
            return await (from lm in CSISContext.Loan_Master
                          where lm.Mem_Id == memId && lm.Loan_Type == loanType && !lm.Loan_Delete && lm.Voc_Status == "V" && lm.BrCode == brCode
                          orderby lm.Loan_No
                          select new DtoLoanNo { Loan_Id = lm.Loan_Id, Loan_No = lm.Loan_No }).AsNoTracking().ToListAsync();
        }

        /// <summary>A ledger line: the loan/member header copied, plus the transaction's amounts when given.</summary>
        private static rptLoanLedger Line(rptLoanLedger h, Loan_Trn? t) => new rptLoanLedger
        {
            Loan_Id = h.Loan_Id, Mem_Id = h.Mem_Id, Loan_No = h.Loan_No, App_No = h.App_No, Res_No = h.Res_No, Res_Date = h.Res_Date,
            San_Amt = h.San_Amt, Prl_Prd = h.Prl_Prd, Int_Prd = h.Int_Prd, Reim_LNo = h.Reim_LNo, Reim_DvNo = h.Reim_DvNo,
            Mort_SlNo = h.Mort_SlNo, Roi = h.Roi, Pi = h.Pi, Inst_Amt = h.Inst_Amt, Scheme_Name = h.Scheme_Name, SRO_Name = h.SRO_Name,
            MemberNo = h.MemberNo, PerNo = h.PerNo, MemberName = h.MemberName, Token_PersonNo = h.Token_PersonNo, MobileNo = h.MobileNo,
            PANNo = h.PANNo, AadharNo = h.AadharNo, SmartCardNo = h.SmartCardNo, Address = h.Address,
            Trn_Id = t?.Trn_Id ?? 0, Trn_SlNo = t?.Trn_SlNo ?? 0, Trn_Status = t?.Trn_Status, Trn_Date = t?.Trn_Date ?? default,
            Disb_Amt = t?.Disb_Amt ?? 0, Prl_Dem = t?.Prl_Dem ?? 0, PrlColl_Amt = t?.PrlColl_Amt ?? 0,
            IntCalc_Amt = t?.IntCalc_Amt ?? 0, IntColl_Amt = t?.IntColl_Amt ?? 0,
            IODCalc_Amt = t?.IODCalc_Amt ?? 0, IODColl_Amt = t?.IODColl_Amt ?? 0,
            PICalc_Amt = t?.PICalc_Amt ?? 0, PIColl_Amt = t?.PIColl_Amt ?? 0
        };
        public async Task<List<rptLoanOutstanding>> GetLoanOutstandingWithAgewise(DateTime toDate, int loanType, string brCode)
        {
            DateTime asOn = toDate.Date, periodEnd = toDate.Date.AddDays(1);
            var loans = await (from t in CSISContext.Loan_Trn
                               join lm in CSISContext.Loan_Master on t.Loan_Id equals lm.Loan_Id
                               join ls in CSISContext.Loan_Schemes on lm.Scheme_Id equals ls.Scheme_Id
                               join mm in CSISContext.mem_master on lm.Mem_Id equals mm.mem_id
                               where lm.Loan_Type == loanType && !lm.Loan_Delete && lm.Voc_Status == "V" && !t.TrnTr_Delete && t.Voc_Status == "V"
                                     && t.Trn_Date < periodEnd
                                     && t.BrCode == brCode && lm.BrCode == brCode && ls.BrCode == brCode && mm.brcode == brCode
                               group t by new { lm.Loan_Id, lm.Loan_No, lm.Mem_Id, mm.memberno, mm.perno, mm.membername, lm.Scheme_Id, ls.Scheme_Name, lm.Roi, lm.Prl_Prd, lm.San_Date } into g
                               select new rptLoanOutstanding
                               {
                                   Loan_Id = g.Key.Loan_Id,
                                   Loan_No = g.Key.Loan_No,
                                   Mem_Id = g.Key.Mem_Id,
                                   MemberNo = g.Key.memberno,
                                   PerNo = g.Key.perno,
                                   MemberName = g.Key.membername,
                                   Scheme_Id = g.Key.Scheme_Id,
                                   Scheme_Name = g.Key.Scheme_Name,
                                   Roi = g.Key.Roi,
                                   Prl_Prd = g.Key.Prl_Prd,
                                   Disb_Date = g.Min(x => x.Disb_Amt > 0 ? x.Disb_Date ?? (DateTime?)x.Trn_Date : null) ?? g.Key.San_Date,
                                   Trn_Date = g.Max(x => x.Trn_Date),
                                   Disb_Amt = g.Sum(x => x.Disb_Amt),
                                   PrlColl_Amt = g.Sum(x => x.PrlColl_Amt),
                                   Prl_Sched = g.Sum(x => x.Prl_Sched),
                                   Prl_Dem = g.Sum(x => x.Prl_Dem),
                                   IntCalc_Amt = g.Sum(x => x.IntCalc_Amt),
                                   IntCalc_Date = g.Max(x => x.IntCalc_Date),
                                   IntColl_Amt = g.Sum(x => x.IntColl_Amt),
                                   IODCalc_Amt = g.Sum(x => x.IODCalc_Amt),
                                   IODColl_Amt = g.Sum(x => x.IODColl_Amt),
                                   PICalc_Amt = g.Sum(x => x.PICalc_Amt),
                                   PICalc_Date = g.Max(x => x.PICalc_Date),
                                   PIColl_Amt = g.Sum(x => x.PIColl_Amt)
                               }).AsNoTracking().ToListAsync();

            // Ignore floating-point residue from migrated accounts at the currency precision.
            static double Balance(double debit, double credit) =>
                Math.Max(0, Math.Round(debit - credit, 2, MidpointRounding.AwayFromZero));
            foreach (var os in loans)
            {
                os.Prl_OS = Balance(os.Disb_Amt, os.PrlColl_Amt);
                os.Prl_OD = Math.Min(os.Prl_OS, Balance(os.Prl_Dem, os.PrlColl_Amt));
                os.Int_Bal = Balance(os.IntCalc_Amt, os.IntColl_Amt);
                os.IOD_Bal = Balance(os.IODCalc_Amt, os.IODColl_Amt);
                os.PI_Bal = Balance(os.PICalc_Amt, os.PIColl_Amt);
            }
            loans = loans.Where(l => l.Prl_OS > 0 || l.Int_Bal > 0 || l.IOD_Bal > 0 || l.PI_Bal > 0)
                         .OrderBy(l => l.Scheme_Id).ThenBy(l => l.Loan_No).ThenBy(l => l.Loan_Id).ToList();

            // every principal demand up to the date, oldest first, for the age buckets
            var demands = (await (from t in CSISContext.Loan_Trn
                                  join lm in CSISContext.Loan_Master on t.Loan_Id equals lm.Loan_Id
                                  where lm.Loan_Type == loanType && !lm.Loan_Delete && lm.Voc_Status == "V" && !t.TrnTr_Delete && t.Voc_Status == "V"
                                        && t.Prl_Dem > 0 && t.Trn_Date < periodEnd
                                        && t.BrCode == brCode && lm.BrCode == brCode
                                  select new { t.Loan_Id, DueDate = t.Due_Date ?? t.Trn_Date, t.Prl_Dem }).AsNoTracking().ToListAsync())
                          .GroupBy(d => d.Loan_Id)
                          .ToDictionary(g => g.Key, g => g.OrderBy(d => d.DueDate).ToList());

            foreach (var os in loans)
            {
                if (os.Prl_OD <= 0 || !demands.TryGetValue(os.Loan_Id, out var dueList)) continue;

                // collections clear the oldest demands first; the oldest one left unpaid dates the overdue
                double collected = os.PrlColl_Amt;
                DateTime? oldestUnpaid = null;
                foreach (var d in dueList)
                {
                    if (Math.Round(collected - d.Prl_Dem, 2, MidpointRounding.AwayFromZero) >= 0) { collected -= d.Prl_Dem; continue; }
                    oldestUnpaid = d.DueDate;
                    break;
                }
                if (oldestUnpaid == null) continue;

                int months = Utilities.GetMonthsBetween(oldestUnpaid.Value, asOn);
                if (months <= 3) os.OD3M = os.Prl_OD;
                else if (months <= 6) os.OD3M_6M = os.Prl_OD;
                else if (months <= 12) os.OD7M_12M = os.Prl_OD;
                else if (months <= 24) os.OD13M_24M = os.Prl_OD;    // TSIS put this band into OD25M_36M
                else if (months <= 36) os.OD25M_36M = os.Prl_OD;
                else os.OD37M_Above = os.Prl_OD;
            }
            return loans;
        }

        // ECS Final Demand posts the principal, interest and penal demand on the loan ledger.
        // A historical DCB uses those posted amounts and the collections through the selected day.
        private async Task<List<rptLoanDCB>> GetEcsLoanDCB(DateTime start, DateTime to, string branch)
        {
            var end = to.Date.AddDays(1);
            var rows = await (from t in CSISContext.Loan_Trn
                              join l in CSISContext.Loan_Master on t.Loan_Id equals l.Loan_Id
                              join s in CSISContext.Loan_Schemes on l.Scheme_Id equals s.Scheme_Id
                              join m in CSISContext.mem_master on l.Mem_Id equals m.mem_id
                              where t.BrCode == branch && l.BrCode == branch && s.BrCode == branch && m.brcode == branch &&
                                  !t.TrnTr_Delete && !l.Loan_Delete && t.Voc_Status == "V" && l.Voc_Status == "V" &&
                                  l.Loan_Type == 1 && t.Trn_Date < end
                              group t by new { l.Loan_Id, l.Loan_No, l.Scheme_Id, s.Scheme_Name, l.Mem_Id, m.memberno, m.membername } into g
                              where g.Max(t => t.Trn_Date) >= start || g.Sum(t => t.Disb_Amt - t.PrlColl_Amt) > 0 ||
                                  g.Sum(t => t.IntCalc_Amt - t.IntColl_Amt) > 0 || g.Sum(t => t.PICalc_Amt - t.PIColl_Amt) > 0 ||
                                  g.Sum(t => t.IODCalc_Amt - t.IODColl_Amt) > 0
                              orderby g.Key.Scheme_Id, g.Key.Loan_No, g.Key.Loan_Id
                              select new rptLoanDCB {
                                  Loan_Id = g.Key.Loan_Id, Loan_No = g.Key.Loan_No, Scheme_Id = g.Key.Scheme_Id, Scheme_Name = g.Key.Scheme_Name,
                                  Mem_Id = g.Key.Mem_Id, MemberNo = g.Key.memberno, MemberName = g.Key.membername,
                                  Loan_OS = g.Sum(t => t.Disb_Amt - t.PrlColl_Amt),
                                  ArrPrlDem = g.Sum(t => t.Trn_Date < start ? t.Prl_Dem - t.PrlColl_Amt : 0),
                                  ArrIntDem = g.Sum(t => t.Trn_Date < start ? t.IntCalc_Amt - t.IntColl_Amt : 0),
                                  ArrPIDem = g.Sum(t => t.Trn_Date < start ? t.PICalc_Amt - t.PIColl_Amt : 0),
                                  ArrIODDem = g.Sum(t => t.Trn_Date < start ? t.IODCalc_Amt - t.IODColl_Amt : 0),
                                  CurrPrlDem = g.Sum(t => t.Trn_Date >= start ? t.Prl_Dem : 0),
                                  CurrIntDem = g.Sum(t => t.Trn_Date >= start ? t.IntCalc_Amt : 0),
                                  CurrPIDem = g.Sum(t => t.Trn_Date >= start ? t.PICalc_Amt : 0),
                                  CurrIODDem = g.Sum(t => t.Trn_Date >= start ? t.IODCalc_Amt : 0),
                                  PrlColl_Amt = g.Sum(t => t.Trn_Date >= start ? t.PrlColl_Amt : 0),
                                  IntColl_Amt = g.Sum(t => t.Trn_Date >= start ? t.IntColl_Amt : 0),
                                  PIColl_Amt = g.Sum(t => t.Trn_Date >= start ? t.PIColl_Amt : 0),
                                  IODColl_Amt = g.Sum(t => t.Trn_Date >= start ? t.IODColl_Amt : 0)
                              }).ToListAsync();
            var suspense = await CSISContext.Mem_Trn.Where(t => t.BrCode == branch && !t.MemTrn_Delete &&
                    t.Voc_Status == "V" && t.Trn_Type == 1 && t.Trn_Date < end)
                .GroupBy(t => t.Mem_Id).Select(g => new { g.Key, Balance = g.Sum(t => t.Pmt_Amt - t.Rpt_Amt) })
                .ToDictionaryAsync(x => x.Key, x => x.Balance);
            foreach (var r in rows)
            {
                r.TotalPrlDem = Math.Max(0, r.ArrPrlDem) + r.CurrPrlDem;
                r.TotalIntDem = Math.Max(0, r.ArrIntDem) + r.CurrIntDem;
                r.TotalPIDem = Math.Max(0, r.ArrPIDem) + r.CurrPIDem;
                r.TotalIODDem = Math.Max(0, r.ArrIODDem) + r.CurrIODDem;
                var openingAdvance = Math.Max(0, -r.ArrPrlDem);
                r.AdvPrlDuring = Math.Max(0, r.PrlColl_Amt - r.TotalPrlDem);
                r.PrlColl_Amt -= r.AdvPrlDuring;
                r.AdvPrlBefore = Math.Min(openingAdvance, Math.Max(0, r.TotalPrlDem - r.PrlColl_Amt));
                r.AdvPrl = openingAdvance - r.AdvPrlBefore;
                r.PrlBal = r.TotalPrlDem - r.PrlColl_Amt - r.AdvPrlBefore;
                r.IntBal = r.TotalIntDem - r.IntColl_Amt;
                r.PIBal = r.TotalPIDem - r.PIColl_Amt;
                r.IODBal = r.TotalIODDem - r.IODColl_Amt;
                var demand = r.TotalPrlDem + r.TotalIntDem + r.TotalPIDem + r.TotalIODDem;
                var collected = r.PrlColl_Amt + r.IntColl_Amt + r.PIColl_Amt + r.IODColl_Amt + r.AdvPrlBefore;
                r.Recper = demand > 0 ? 100 * collected / demand : 0;
                // Member suspense appears once even when several of the member's loans are in the report.
                if (suspense.Remove(r.Mem_Id, out var due)) r.Due_To = due;
            }
            return rows;
        }

        public  async Task<List<rptLoanDCB>> GetLoanDCB(DateTime fromDate, DateTime toDate,string brCode, int loanType)
        {
            
            if (loanType == 1) return await GetEcsLoanDCB(fromDate.Date, toDate, brCode);
            List<rptLoanDCB> dcbList = new List<rptLoanDCB>();
            double _advPrl = 0, _advPrlDuring = 0, _advPrlBefore = 0;
            double _prlBal = 0, _intBal = 0, _iodBal = 0, _piBal = 0;
            double _prlDem = 0;
            double _totalDem = 0, _totalColl = 0, _totalBal = 0;
            double _recper = 0;
            double _dueToAmt = 0;
            DateTime demandDate = toDate.Date.AddDays(1);
            try
            {
                #region query
                dcbList = CSISContext.Database.SqlQueryRaw<rptLoanDCB>(
                            @"With Dt1
                        AS ( 
	                        SELECT Loan_Trn.Loan_id, Loan_Master.Mem_Id,Loan_Master.Scheme_Id, Loan_Schemes.Scheme_Name,Loan_Master.Loan_No, 
	                        Mem_Master.memberNo, Mem_Master.memberName, Mem_Master.PreAdd1,Mem_Master.PreAdd2, Mem_Master.PreAdd3,Mem_Master.PrePin, 
	                        Sum(Loan_Trn.Disb_Amt) AS Disb_Amt, 
                            Sum(Loan_Trn.Disb_Amt) - Sum(Loan_Trn.PrlColl_Amt)  AS Loan_OS, 
                            Sum(Loan_Trn.Prl_Sched) - Sum(Loan_Trn.PrlColl_Amt) AS ArrPrlDem, 
	                        Sum(Loan_Trn.IntCalc_Amt) - Sum(Loan_Trn.IntColl_Amt) AS ArrIntDem, Sum(Loan_Trn.IODCalc_Amt) -  Sum(Loan_Trn.IODColl_Amt) AS ArrIODDem, 
	                        Sum(Loan_Trn.PICalc_Amt) - Sum(Loan_Trn.PIColl_Amt) AS ArrPIDem, 
	                        0 AS CurrPrlDem, 0 AS CurrIntDem, 0 AS CurrIODDem, 0 AS CurrPIDem,0 As PrlColl_Amt, 0 AS IntColl_Amt, 0 AS IODColl_Amt, 0 AS PIColl_Amt 
	                        FROM ((Loan_Trn INNER JOIN Loan_Master ON Loan_Trn.Loan_id = Loan_Master.Loan_id) 
	                        INNER JOIN Loan_Schemes ON Loan_Master.Scheme_Id = Loan_Schemes.Scheme_Id) 
	                        INNER JOIN Mem_Master ON Loan_Master.mem_Id = Mem_Master.mem_Id 
	                        Where Loan_Trn.Trn_Date <@fromDate  And Loan_Trn.TrnTr_Delete = false AND Loan_Master.Loan_Delete = false 
                            And Loan_Master.Loan_Type = @loanType And Loan_Trn.brCode = @brCode AND Loan_Trn.voc_status = 'V' AND mem_master.brcode = @brCode AND Loan_Master.brcode = @brCode AND Loan_Schemes.brcode = @brCode
	                        GROUP BY Loan_Trn.Loan_id, Loan_Master.Mem_Id,Loan_Master.Scheme_Id,Loan_Schemes.Scheme_Name,Loan_Master.Loan_No,Mem_Master.memberNo, Mem_Master.memberName, 
	                        Mem_Master.PreAdd1 , Mem_Master.PreAdd2, Mem_Master.PreAdd3, Mem_Master.PrePin 
	                        Having Sum(Loan_Trn.Disb_Amt) - Sum(Loan_Trn.PrlColl_Amt) > 0
                         UNION
	                        SELECT Loan_Trn.Loan_id, Loan_Master.Mem_Id,Loan_Master.Scheme_Id, Loan_Schemes.Scheme_Name, Loan_Master.Loan_No, 
	                        Mem_Master.memberNo, Mem_Master.memberName, Mem_Master.PreAdd1, Mem_Master.PreAdd2, Mem_Master.PreAdd3, Mem_Master.PrePin, 
	                        Loan_Trn.Disb_Amt,0 AS Loan_OS, 0 AS ArrPrlDem, 0 AS ArrIntDem, 0 AS ArrIODDem, 0 AS ArrPIDem,   Sum(Loan_Trn.Prl_Sched) AS CurrPrlDem, Sum(Loan_Trn.IntCalc_Amt) AS CurrIntDem, Sum(Loan_Trn.IODCalc_Amt) AS CurrIODDem, Sum(Loan_Trn.PICalc_Amt) AS CurrPIDem, 
	                        0 As PrlColl_Amt, 0 AS IntColl_Amt, 0 AS IODColl_Amt, 0 AS PIColl_Amt
	                        FROM ((Loan_Trn INNER JOIN Loan_Master ON Loan_Trn.Loan_id = Loan_Master.Loan_id) INNER JOIN Loan_Schemes ON Loan_Master.Scheme_Id = Loan_Schemes.Scheme_Id) 
	                        INNER JOIN Mem_Master ON Loan_Master.mem_Id = Mem_Master.mem_Id 
	                        WHERE Loan_Trn.Trn_Date >= @fromDate  AND Loan_Trn.Trn_Date <= @demandDate AND Loan_Trn.TrnTr_Delete = false AND Loan_Master.Loan_Delete = false 
                            AND Loan_Master.Loan_Type = @loanType And Loan_Trn.brCode = @brCode AND Loan_Trn.voc_status = 'V' AND mem_master.brcode = @brCode AND Loan_Master.brcode = @brCode AND Loan_Schemes.brcode = @brCode
	                        GROUP BY Loan_Trn.Loan_id, Loan_Master.Mem_Id,Loan_Master.Scheme_Id,Loan_Schemes.Scheme_Name,Loan_Master.Loan_No,Mem_Master.memberNo, Mem_Master.memberName, 
	                        Mem_Master.PreAdd1 , Mem_Master.PreAdd2, Mem_Master.PreAdd3, Mem_Master.PrePin, Loan_Trn.Disb_Amt 
                        UNION
	                        SELECT Loan_Trn.Loan_id, Loan_Master.Mem_Id,Loan_Master.Scheme_Id, Loan_Schemes.Scheme_Name, Loan_Master.Loan_No, 
	                        Mem_Master.memberNo, Mem_Master.memberName, Mem_Master.PreAdd1, Mem_Master.PreAdd2, Mem_Master.PreAdd3, Mem_Master.PrePin, 
	                        Loan_Trn.Disb_Amt, Sum(Loan_Trn.Disb_Amt) - Sum(Loan_Trn.PrlColl_Amt)  AS Loan_OS, 
                            0 AS ArrPrlDem, 0 AS ArrIntDem, 0 AS ArrIODDem, 0 AS ArrPIDem,   0 AS CurrPrlDem,  0 AS CurrIntDem, 0 AS CurrIODDem, 0  AS CurrPIDem, 
	                        Sum(Loan_Trn.PrlColl_Amt) AS PrlColl_Amt, Sum(Loan_Trn.IntColl_Amt) AS IntColl_Amt,  Sum(Loan_Trn.IODColl_Amt) AS IODColl_Amt,Sum(Loan_Trn.PIColl_Amt) AS PIColl_Amt 
	                        FROM ((Loan_Trn INNER JOIN Loan_Master ON Loan_Trn.Loan_id = Loan_Master.Loan_id) INNER JOIN Loan_Schemes ON Loan_Master.Scheme_Id = Loan_Schemes.Scheme_Id) 
	                        INNER JOIN Mem_Master ON Loan_Master.mem_Id = Mem_Master.mem_Id 
	                        WHERE Loan_Trn.Trn_Date >= @fromDate  AND Loan_Trn.Trn_Date <= @toDate AND Loan_Trn.TrnTr_Delete = false AND Loan_Master.Loan_Delete = false 
                            AND Loan_Master.Loan_Type = @loanType  And Loan_Trn.brCode = @brCode AND Loan_Trn.voc_status = 'V' AND mem_master.brcode = @brCode AND Loan_Master.brcode = @brCode AND Loan_Schemes.brcode = @brCode
	                        GROUP BY Loan_Trn.Loan_id, Loan_Master.Mem_Id,Loan_Master.Scheme_Id,Loan_Schemes.Scheme_Name,Loan_Master.Loan_No,Mem_Master.memberNo, Mem_Master.memberName, 
	                        Mem_Master.PreAdd1 , Mem_Master.PreAdd2, Mem_Master.PreAdd3, Mem_Master.PrePin, Loan_Trn.Disb_Amt 
                        )
                        SELECT Loan_Id , Mem_Id,Scheme_Id, Scheme_Name,Loan_No,MemberNo, MemberName, PreAdd1,PreAdd2, PreAdd3,PrePin, 
	                    Sum(Disb_Amt) AS Disb_Amt, Sum(Loan_OS) AS Loan_OS, Sum(ArrPrlDem) AS ArrPrlDem, Sum(ArrIntDem) AS ArrIntDem, Sum(ArrIODDem) AS ArrIODDem, 
	                    Sum(ArrPIDem) AS ArrPIDem, 	Sum(CurrPrlDem) AS CurrPrlDem, Sum(CurrIntDem) AS CurrIntDem, Sum(CurrIODDem) AS CurrIODDem, Sum(CurrPIDem) AS CurrPIDem,
	                    Sum(PrlColl_Amt) As PrlColl_Amt, Sum(IntColl_Amt) AS IntColl_Amt, Sum(IODColl_Amt) AS IODColl_Amt, Sum(PIColl_Amt) AS PIColl_Amt 
	                    , 0 AS AdvPrl, 0 AS AdvPrlBefore, 0 AS AdvPrlDuring, 0 AS Recper, 0 AS Due_To,
                      0 AS PrlBal, 0 AS IntBal, 0 AS IODBal, 0 AS PIBal,
                      0 AS TotalPrlDem, 0 AS TotalIntDem, 0 AS TotalIODDem, 0 AS TotalPIDem,
                      (SELECT m.perno FROM mem_master m WHERE m.mem_id = Dt1.Mem_Id AND m.brcode = @brCode) AS PerNo,
                      (SELECT m.token_personno FROM mem_master m WHERE m.mem_id = Dt1.Mem_Id AND m.brcode = @brCode) AS Token_PersonNo
                        FROM Dt1
	                    GROUP BY Loan_id, Mem_Id, Scheme_Id,Scheme_Name,Loan_No,memberNo, memberName, PreAdd1,PreAdd2, PreAdd3,PrePin
	                    ORDER BY Scheme_Id, Loan_No"
                            , new NpgsqlParameter("@fromDate", fromDate)
                            , new NpgsqlParameter("@toDate", toDate)
                            , new NpgsqlParameter("@loanType",loanType)
                            , new NpgsqlParameter("@demandDate", demandDate)
                            , new NpgsqlParameter ("@brCode",brCode )).ToList();
                #endregion 

                foreach (var dcb in dcbList)
                {
                    _advPrl = 0; _advPrlBefore = 0; _advPrlDuring = 0;
                    if (dcb.ArrPrlDem < 0)
                    {
                        _advPrl = Math.Abs(dcb.ArrPrlDem);
                        //_advPrlDuring = Math.Abs(dcb.ArrPrlDem);
                        dcb.ArrPrlDem = 0;
                    }
                    if (dcb.ArrIntDem < 0) dcb.ArrIntDem = 0;
                    if (dcb.ArrIODDem < 0) dcb.ArrIODDem = 0;
                    if (dcb.ArrPIDem < 0) dcb.ArrPIDem = 0;
                    _prlBal = dcb.ArrPrlDem + dcb.CurrPrlDem - dcb.PrlColl_Amt;
                    _intBal = dcb.ArrIntDem + dcb.CurrIntDem - dcb.IntColl_Amt;
                    _iodBal = dcb.ArrIODDem + dcb.CurrIODDem - dcb.IODColl_Amt;
                    _piBal = dcb.ArrPIDem + dcb.CurrPIDem - dcb.PIColl_Amt;

                    if (_prlBal < 0)
                    {
                        _advPrlDuring = Math.Abs(_prlBal);
                        dcb.PrlColl_Amt -= _advPrlDuring;
                        _prlBal = 0;
                    }
                    _totalColl = dcb.PrlColl_Amt + dcb.IntColl_Amt + dcb.IODColl_Amt + dcb.PIColl_Amt;
                    if (_prlBal > 0 && _advPrl > 0)
                    {
                        if (_advPrl >= _prlBal)
                        {
                            _advPrlBefore = _prlBal;
                            _advPrl -= _advPrlBefore;
                        }
                        else
                        {
                            _advPrlBefore = _advPrl;
                            _advPrl = 0;
                        }
                        _prlBal -= _advPrlBefore;
                    }
                    _totalColl = dcb.PrlColl_Amt + dcb.IntColl_Amt + dcb.IODColl_Amt + dcb.PIColl_Amt;
                    dcb.PrlBal = _prlBal;
                    dcb.IntBal = _intBal;
                    dcb.IODBal = _iodBal;
                    dcb.PIBal = _piBal;
                    _totalBal = _prlBal + _intBal + _iodBal + _piBal;
                    _totalDem = dcb.ArrPIDem + dcb.CurrPIDem + dcb.ArrIntDem + dcb.CurrIntDem + dcb.ArrIODDem + dcb.CurrIODDem + dcb.ArrPrlDem + dcb.CurrPrlDem;
                    if (_totalColl > 0)
                    {
                        _recper = (_totalColl / _totalDem) * 100;
                    }
                    else
                        _recper = 0;

                    /// BEGIN - calculate current demand upto date, then update totals
                    #region Calculate Current Demand
                    DateTime _firstIntDueDate = toDate.Date;
                    DateTime _maxTrnDate = toDate.Date;
                    DateTime _maxDueDate = toDate.Date;
                    DateTime _piFromDate = toDate.Date;

                    DateTime _intfromDate = toDate.Date;
                    //int _intApplication = 0;
                    //DatabaseLoan dbLoan = new DatabaseLoan();
                    LoanInterestCalculatedItems intItems = new LoanInterestCalculatedItems();
                    intItems = await CalculateLnDuesHSIS_ForDCB(dcb.Loan_Id, toDate.Date, toDate.Date);
                    #endregion

                    _prlDem = CalculatePrincipalDemandHSIS_ForDCB(dcb.Loan_Id, toDate.Date);

                    /// update current demand
                    dcb.TotalPrlDem = dcb.ArrPrlDem + dcb.CurrPrlDem + _prlDem;
                    dcb.TotalIntDem = dcb.ArrIntDem + dcb.CurrIntDem + intItems.InterestCalculatAmt;
                    dcb.TotalIODDem = dcb.ArrIODDem + dcb.CurrIODDem + intItems.IODCalculateAmt;
                    dcb.TotalPIDem = dcb.ArrPIDem + dcb.CurrPIDem + intItems.PICalculateAmt;

                    /// update balance with current demand
                    dcb.PrlBal += _prlDem;
                    dcb.IntBal += intItems.InterestCalculatAmt;
                    dcb.IODBal += intItems.IODCalculateAmt;
                    dcb.PIBal += intItems.PICalculateAmt;

                    if (_recper > 100) _recper = 0;
                    dcb.Recper = _recper;
                    dcb.AdvPrlDuring = _advPrlDuring;
                    dcb.AdvPrlBefore = _advPrlBefore;
                    dcb.AdvPrl = _advPrl;
                    //_dueToAmt = 0;
                    //_dueToAmt = await  _memTrnRepository.GetmemTrnTotalSuspenseAmount(dcb.Mem_Id, 1);
                    
                    dcb.Due_To = _dueToAmt;
                }
            }
            catch (Exception)
            {
                throw;
            }
            return dcbList;
        }
        public async Task<List<rptLoanDisbursementHSIS>> GetLoanDisbursement(DateTime fromDate, DateTime toDate, int loanType, string brCode)
        {
            List<rptLoanDisbursementHSIS> loanList = new List<rptLoanDisbursementHSIS>();
            try
            {
                #region sql query
                //        loanList = CSISContext.Database.SqlQueryRaw<rptLoanDisbursementHSIS>(
                //                    @"SELECT Loan_Master.Mem_Id,Loan_Master.Loan_Id,Loan_Master.Loan_No, Mem_Master.memberNo, Mem_Master.PerNo, Mem_Master.memberName, 
                //                        Loan_Master.San_date, Loan_Master.San_amt, Loan_Master.Prl_Prd, 
                //Loan_Master.roi, Loan_Master.pi, Loan_Schemes.Scheme_Name,Loan_Trn.Disb_Date, Loan_Trn.Disb_Amt,  
                //                        Fin_Voucher_Bank.fvb_Cheque_No, Fin_Voucher_Bank.fvb_Cheque_Date, Loan_Trn.voc_id,Fin_Voucher.Voc_No,Fin_Voucher_Bank.fvb_Bank_Name
                //                FROM    Loan_Master INNER JOIN
                //                        Loan_Trn ON Loan_Master.Loan_id = Loan_Trn.Loan_Id INNER JOIN
                //                        Loan_Schemes ON Loan_Master.Scheme_Id = Loan_Schemes.Scheme_Id INNER JOIN
                //                        Fin_Voucher ON Loan_Master.voc_Id = Fin_Voucher.Voc_Id INNER JOIN
                //                        mem_master ON Loan_Master.Mem_Id = Mem_Master.mem_Id LEFT OUTER JOIN
                //                        Fin_Voucher_Bank ON Fin_Voucher.Voc_Id = Fin_Voucher_Bank.Voc_Id
                //                WHERE  (Loan_Master.Loan_Type = @loanType) AND (Loan_Master.Loan_Delete = false) AND (Loan_Trn.TrnTr_Delete = false)
                //                        AND  ( CAST(Loan_Trn.Disb_Date  AS Date) BETWEEN @fromDate AND @toDate)
                //                ORDER BY Loan_Schemes.Scheme_Name, Loan_Master.Loan_No "
                //                    , new NpgsqlParameter("@fromDate", fromDate)
                //                    , new NpgsqlParameter("@toDate", toDate.Date)
                //                    , new NpgsqlParameter("@loanType", loanType)).ToList();
                #endregion

                #region linq
                var loanListTmp =await  (from lm in CSISContext.Loan_Master // Replace YourLoanMasterEntity
                                join lt in CSISContext.Loan_Trn // Replace YourLoanTrnEntity
                                    on lm.Loan_Id equals lt.Loan_Id
                                join ls in CSISContext.Loan_Schemes // Replace YourLoanSchemesEntity
                                    on lm.Scheme_Id equals ls.Scheme_Id
                                join fv in CSISContext.Fin_Voucher // Replace YourFinVoucherEntity
                                    on lt.Voc_Id equals fv.Voc_Id
                                join mm in CSISContext.mem_master // Replace YourMemMasterEntity
                                    on lm.Mem_Id equals mm.mem_id
                                // optional bank row: filter inside the join so cash disbursements are kept. A batch
                                // disbursement voucher carries one bank row per member, so match the member as well.
                                join fvb in CSISContext.Fin_Voucher_Bank.Where(b => b.BrCode == brCode && b.Voc_Status == "V" && !b.Fvb_Delete)
                                    on new { fv.Voc_Id, lm.Mem_Id } equals new { fvb.Voc_Id, fvb.Mem_Id } into fvbLeft
                                from fvb in fvbLeft.OrderBy(b => b.Fvb_Id).Take(1).DefaultIfEmpty()
                                where lm.Loan_Type == loanType &&
                                      lm.Loan_Delete == false &&
                                      lt.TrnTr_Delete == false && lt.Disb_Amt > 0 &&
                                      lt.Disb_Date >= fromDate.Date &&
                                      lt.Disb_Date < toDate.Date.AddDays(1) &&
                                      lm.BrCode == brCode && lm.Voc_Status == "V" &&
                                      lt.BrCode == brCode && lt.Voc_Status == "V" &&
                                      fv.BrCode == brCode && fv.Voc_Status == "V" && !fv.Voc_Delete &&
                                      mm.brcode == brCode && ls.BrCode == brCode
                                orderby ls.Scheme_Name, lm.Loan_No
                                select new rptLoanDisbursementHSIS
                                {
                                    Mem_Id = lm.Mem_Id,
                                    MemberNo = mm.memberno,
                                    PerNo = mm.perno,
                                    MemberName = mm.membername,
                                    Loan_No = lm.Loan_No,
                                    San_Date = lm.San_Date,
                                    San_Amt = lm.San_Amt,
                                    Prl_Prd = lm.Prl_Prd,
                                    Roi = lm.Roi,
                                    Pi = lm.Pi,
                                    Scheme_Name = ls.Scheme_Name,
                                    Disb_Date = lt.Disb_Date,
                                    Disb_Amt = lt.Disb_Amt,
                                    Voc_Id = lt.Voc_Id,
                                    Voc_No = fv.Voc_No,
                                    Fvb_Cheque_No = fvb.Fvb_Cheque_No,
                                    Fvb_Cheque_Date = fvb.Fvb_Cheque_Date,
                                    Fvb_Bank_Name = fvb.Fvb_Bank_Name
                                }).ToListAsync();
                #endregion 

                if (loanListTmp != null) loanList = loanListTmp;
            }
            catch (Exception)
            {
                throw;
            }
            return loanList;
        }

        #region dependend methods
        public async Task<List<rptLoanOutstanding>> GetLoanOutstanding(DateTime toDate, int loanType,string brCode)
        {
            List<rptLoanOutstanding> loanList = new List<rptLoanOutstanding>();
            try
            {
                var loanListTmp = await (from t in CSISContext.Loan_Trn
                                         join l in CSISContext.Loan_Master on t.Loan_Id equals l.Loan_Id
                                         join m in CSISContext.mem_master on l.Mem_Id equals m.mem_id
                                         join scheme in CSISContext.Loan_Schemes.Where(s => s.BrCode == brCode) on l.Scheme_Id equals scheme.Scheme_Id into schemes
                                         from s in schemes.DefaultIfEmpty()
                                         where t.Trn_Date.Date <= toDate.Date &&
                                               t.TrnTr_Delete == false &&
                                               l.Loan_Delete == false &&
                                               l.Loan_Type == loanType &&
                                               t.BrCode == brCode && t.Voc_Status =="V" &&
                                               l.BrCode == brCode && l.Voc_Status =="V" &&
                                               m.brcode == brCode
                                         group new { t, l, m, s } by new
                                         {
                                             t.Loan_Id,
                                             l.Loan_No,
                                             l.Mem_Id,
                                             m.memberno,
                                             m.perno,
                                             m.membername,
                                             l.Scheme_Id,
                                             s.Scheme_Name,
                                             l.Roi,
                                             l.Prl_Prd,
                                             Disb_Date = l.San_Date // Assuming San_date maps to Disb_Date
                                         } into g
                                         where (g.Sum(x => x.t.Disb_Amt) - g.Sum(x => x.t.PrlColl_Amt)) > 0 ||
                                               (g.Sum(x => x.t.IntCalc_Amt) - g.Sum(x => x.t.IntColl_Amt)) > 0 ||
                                               (g.Sum(x => x.t.IODCalc_Amt) - g.Sum(x => x.t.IODColl_Amt)) > 0 ||
                                               (g.Sum(x => x.t.PICalc_Amt) - g.Sum(x => x.t.PIColl_Amt)) > 0
                                         orderby g.Key.Scheme_Id, g.Key.Loan_No
                                         select new rptLoanOutstanding
                                         {
                                             Loan_Id = g.Key.Loan_Id,
                                             Loan_No = g.Key.Loan_No,
                                             Mem_Id = g.Key.Mem_Id,
                                             MemberNo = g.Key.memberno,
                                             PerNo = g.Key.perno,
                                             MemberName = g.Key.membername,
                                             Scheme_Id = g.Key.Scheme_Id,
                                             Scheme_Name = g.Key.Scheme_Name ?? ("Scheme " + g.Key.Scheme_Id),
                                             Roi = g.Key.Roi,
                                             Prl_Prd = g.Key.Prl_Prd,
                                             Disb_Date = g.Key.Disb_Date,
                                             Disb_Amt = g.Sum(x => x.t.Disb_Amt),
                                             PrlColl_Amt = g.Sum(x => x.t.PrlColl_Amt),
                                             Prl_Sched = g.Sum(x => x.t.Prl_Sched),
                                             Prl_Dem = g.Sum(x => x.t.Prl_Dem),
                                             IntCalc_Amt = g.Sum(x => x.t.IntCalc_Amt),
                                             IntCalc_Date = g.Max(x => x.t.IntCalc_Date),
                                             IntColl_Amt = g.Sum(x => x.t.IntColl_Amt),
                                             IODCalc_Amt = g.Sum(x => x.t.IODCalc_Amt),
                                             IODColl_Amt = g.Sum(x => x.t.IODColl_Amt),
                                             PICalc_Amt = g.Sum(x => x.t.PICalc_Amt),
                                             PICalc_Date = g.Max(x => x.t.PICalc_Date),
                                             PIColl_Amt = g.Sum(x => x.t.PIColl_Amt),
                                             // Calculate outstanding balances in a separate step if needed
                                             // Prl_OS = g.Sum(x => x.t.Disb_Amt) - g.Sum(x => x.t.PrlColl_Amt),
                                             // Int_Bal = g.Sum(x => x.t.IntCalc_Amt) - g.Sum(x => x.t.IntColl_Amt),
                                             // IOD_Bal = g.Sum(x => x.t.IODCalc_Amt) - g.Sum(x => x.t.IODColl_Amt),
                                             // PI_Bal = g.Sum(x => x.t.PICalc_Amt) - g.Sum(x => x.t.PIColl_Amt),
                                         }).ToListAsync();

                // You can calculate Prl_OS, Int_Bal, IOD_Bal, PI_Bal after fetching the initial data:
                foreach (var item in loanListTmp)
                {
                    item.Prl_OS = item.Disb_Amt - item.PrlColl_Amt;
                    item.Prl_OD = Math.Max(0, item.Prl_Dem - item.PrlColl_Amt);
                    item.Int_Bal = item.IntCalc_Amt - item.IntColl_Amt;
                    item.IOD_Bal = item.IODCalc_Amt - item.IODColl_Amt;
                    item.PI_Bal = item.PICalc_Amt - item.PIColl_Amt;
                }
                if (loanListTmp != null) loanList = loanListTmp;
            }
            catch (Exception)
            {
                throw;
            }
            return loanList;
        }
        public async Task<LoanInterestCalculatedItems> CalculateLnDuesHSIS_ForDCB(decimal loanid, DateTime ToDate, DateTime PiToDate)
        {
            DateTime FirstIntDueDate;
            DateTime MaxTrn_Date;
            DateTime? MaxDueDate;
            DateTime IntFromDate;
            DateTime? PIFromDate;
            //DateTime? IODFromDate;
            int Int_Application = 0;
            int PI_Application = 0;
            int IOD_Application = 0;
            double DisbAmt = 0, PrlColl = 0;
            double PrlDemand = 0, IntCalcAmt = 0, IntCollAmt = 0;
            ///PrlSchedule = 0,
            LoanInterestCalculatedItems calcLnDues = new LoanInterestCalculatedItems();
            //string DisbAgency = "S";
            LoanDetailsHL lnDetails = new LoanDetailsHL();
            lnDetails = GetLoanDetailsHL(loanid);
            if (lnDetails == null)
            {
                return calcLnDues;
            }
            DisbAmt = lnDetails.Disb_Amt;
            PrlDemand = lnDetails.Prl_Dem;
            PrlColl = lnDetails.PrlColl_Amt;
            IntCalcAmt = lnDetails.IntCalc_Amt;
            IntCollAmt = lnDetails.IntColl_Amt;

            MaxTrn_Date = lnDetails.Trn_Date;
            MaxDueDate = lnDetails.Due_Date;
            FirstIntDueDate = lnDetails.FirstInt_DueDate;
            PIFromDate = lnDetails.PICalc_Date;
            Int_Application = lnDetails.Int_Application;
            PI_Application = lnDetails.PI_Application;
            IOD_Application = lnDetails.IOD_Application;
            //LoanInterestCalculatedItems calcLnDues = new LoanInterestCalculatedItems();
            double LoanOS = DisbAmt - PrlColl;
            double NonODPrl = DisbAmt - PrlDemand;
            double PrlOD = PrlDemand - PrlColl;
            double IntOD = IntCalcAmt - IntCollAmt;
            double _nonODSocAmt = 0, _nonODFedAmt = 0, _prlCollOrPrlDem = 0;
            double _socOS = 0, _fedOS = 0;
            double _socDisbAmt = 0, _fedDisbAmt = 0;
            double _intCalc = 0;
            //DateTime _intFromDateTmp = (DateTime)lnDetails.IntCalc_Date; /// IntFromDate;
            DateTime _piFromDate = MaxTrn_Date;  // DateTime.Now;
            DateTime _iodFromDate = MaxTrn_Date; // DateTime.Now;
            //DateTime _NextDueDate = DateTime.Now;
            //DateTime _intToDate = ToDate;
            double _piCalc = 0;
            double _iodCalc = 0;
            try
            {
                if (PrlOD < 0) PrlOD = 0;
                if (PrlColl >= PrlDemand)
                    _prlCollOrPrlDem = PrlColl;
                else
                    _prlCollOrPrlDem = PrlDemand;

                List<Loan_Disb> disbList = new List<Loan_Disb>();

                if (lnDetails.IntCalc_Date != null)
                    IntFromDate = (DateTime)lnDetails.IntCalc_Date;
                else
                    IntFromDate = lnDetails.Disb_Date;
                disbList = await GetLoanDisbursementList(loanid, IntFromDate, ToDate);
                if (disbList == null)
                {
                    return calcLnDues;
                }
                if (!GetSocDisbAmt_And_FedDisAmt(loanid, ToDate, out _socDisbAmt, out _fedDisbAmt))
                {
                    return calcLnDues;
                }


                if (!Get_NonOD_And_OS_Soc_Fed(_socDisbAmt, _fedDisbAmt, PrlColl, PrlDemand, out _nonODSocAmt, out _nonODFedAmt, out _socOS, out _fedOS))
                {
                    return calcLnDues;
                }

                /// calculate Interest
                #region calculate interest

                foreach (Loan_Disb disb in disbList)
                {
                    /// fix to date 

                    if (Int_Application == 1)    /// interest on non-od principal
                    {
                        _intCalc += await Raise_Curr_Int_Demand(loanid, _nonODSocAmt, _nonODFedAmt, IntFromDate, disb.Disb_Date);

                    }
                    if (Int_Application == 2)    /// interest on prl outstanding
                    {
                        _intCalc += await Raise_Curr_Int_Demand(loanid, _socOS, _fedOS, IntFromDate, disb.Disb_Date);

                    }
                    _nonODSocAmt += disb.SocDisb_Amt;
                    _nonODFedAmt += disb.Reim_Amt;
                    _socOS += disb.SocDisb_Amt;
                    _fedOS += disb.Reim_Amt;
                    IntFromDate = disb.Disb_Date;

                    if (Int_Application == 1)    /// interest on on-od principal
                    {
                        _intCalc += await Raise_Curr_Int_Demand(loanid, _nonODSocAmt, _nonODFedAmt, IntFromDate, ToDate);

                    }
                    if (Int_Application == 2)    /// interest on prl outstanding
                    {
                        _intCalc += await Raise_Curr_Int_Demand(loanid, _socOS, _fedOS, IntFromDate, ToDate);

                    }
                    calcLnDues.InterestCalculatAmt = _intCalc;
                    calcLnDues.InterestCalculateDate = ToDate;
                }


                if (Int_Application == 1)    /// interest on non-od principal
                {
                    _intCalc += await Raise_Curr_Int_Demand(loanid, _nonODSocAmt, _nonODFedAmt, IntFromDate, ToDate);

                }
                if (Int_Application == 2)    /// interest on prl outstanding
                {
                    _intCalc += await Raise_Curr_Int_Demand(loanid, _socOS, _fedOS, IntFromDate, ToDate);

                }

                calcLnDues.InterestCalculatAmt += _intCalc;
                calcLnDues.InterestCalculateDate = ToDate;
                #endregion

                /// calculate PI
                #region calcualte PI And IOD Calculation

                _piFromDate = MaxTrn_Date;
                /// CALCULATION OF PI TO BE STUDIED IN DEPTH  2022-04-28
                /// Modified on 2022-04-29
                //_piFromDate = MaxTrn_Date;

                /// if maximum due date is greater than current receipt date
                /// get previous of MaxOfDue_Date Prl and Int balances and calculate PI,IOD from MaxOfPICalc_Date to PIToDate

                if (MaxDueDate > PiToDate)
                {

                    if (!Get_PIIOD_ForNonDemandLoans(loanid, MaxDueDate == null ? FirstIntDueDate : (DateTime)MaxDueDate, PIFromDate, PiToDate, PI_Application, IOD_Application, PrlOD, IntOD, out _piCalc, out _iodCalc))
                    {
                        return calcLnDues;
                    }

                    calcLnDues.PICalculateAmt = _piCalc;
                    calcLnDues.IODCalculateAmt = _iodCalc;
                    calcLnDues.PICalcuateDate = PiToDate.Date;
                    calcLnDues.IODCalculateDate = PiToDate.Date;

                }
                else
                {
                    if (PIFromDate == null)
                        if (MaxDueDate != null)
                            PIFromDate = (DateTime)MaxDueDate;
                    if (PIFromDate != null)
                    {
                        if (PI_Application == 1) /// no pi
                        {
                            calcLnDues.PICalculateAmt = 0;
                            calcLnDues.PICalcuateDate = null;
                        }
                        else if (PI_Application == 2)  /// pi on prl od
                        {
                            if (PrlOD > 0)
                            {
                                if (MaxDueDate >= PIFromDate)
                                    calcLnDues.PICalculateAmt = Calc_PI_OnVariable_ROI(loanid, (DateTime)MaxDueDate, PiToDate, PrlOD, "S");
                                else
                                    calcLnDues.PICalculateAmt = Calc_PI_OnVariable_ROI(loanid, (DateTime)PIFromDate, PiToDate, PrlOD, "S");
                                if (calcLnDues.PICalculateAmt > 0)
                                    calcLnDues.PICalcuateDate = PiToDate.Date;
                            }
                            else
                            {
                                calcLnDues.PICalculateAmt = 0;
                                calcLnDues.PICalcuateDate = null;
                            }
                        }
                        else if (PI_Application == 3) /// pi on prl od + int od
                        {
                            if (PrlOD + IntOD > 0)
                            {
                                if (MaxDueDate >= PIFromDate)
                                    calcLnDues.PICalculateAmt = Calc_PI_OnVariable_ROI(loanid, (DateTime)MaxDueDate, PiToDate, PrlOD + IntOD, "S");
                                else
                                    calcLnDues.PICalculateAmt = Calc_PI_OnVariable_ROI(loanid, (DateTime)PIFromDate, PiToDate, PrlOD + IntOD, "S");
                                if (calcLnDues.PICalculateAmt > 0)
                                    calcLnDues.PICalcuateDate = PiToDate.Date;
                            }
                            else
                            {
                                calcLnDues.PICalculateAmt = 0;
                                calcLnDues.PICalcuateDate = null;
                            }
                        }
                        else
                        {
                            calcLnDues.PICalculateAmt = 0;
                            calcLnDues.PICalcuateDate = null;
                        }

                        #region Calculate IOD

                        _iodFromDate = MaxTrn_Date;

                        if (IOD_Application == 1)    /// no iod
                        {
                            calcLnDues.IODCalculateAmt = 0;
                            calcLnDues.IODCalculateDate = null;
                        }
                        else if (IOD_Application == 2) /// iod on prlod
                        {
                            if (PrlOD > 0)
                            {
                                if (MaxDueDate >= PIFromDate)
                                    calcLnDues.IODCalculateAmt = Calc_Int_OnVariable_ROI(PrlOD, loanid, (DateTime)MaxDueDate, PiToDate, "S");
                                else
                                    calcLnDues.IODCalculateAmt = Calc_Int_OnVariable_ROI(PrlOD, loanid, (DateTime)PIFromDate, PiToDate, "S");
                            }
                            else
                            {
                                calcLnDues.IODCalculateAmt = 0;
                                calcLnDues.IODCalculateDate = null;
                            }
                        }
                        else if (IOD_Application == 3) /// iod on prlod + intod
                        {
                            if (PrlOD + IntOD > 0)
                            {
                                if (MaxDueDate >= PIFromDate)
                                    calcLnDues.IODCalculateAmt = Calc_Int_OnVariable_ROI(PrlOD + IntOD, loanid, (DateTime)MaxDueDate, PiToDate, "S");
                                else
                                    calcLnDues.IODCalculateAmt = Calc_Int_OnVariable_ROI(PrlOD + IntOD, loanid, (DateTime)PIFromDate, PiToDate, "S");
                            }
                            else
                            {
                                calcLnDues.IODCalculateAmt = 0;
                                calcLnDues.IODCalculateDate = null;
                            }
                        }
                        if (calcLnDues.IODCalculateAmt > 0)
                            calcLnDues.IODCalculateDate = PiToDate.Date;
                        else
                            calcLnDues.IODCalculateDate = null;
                        #endregion
                    }
                }
                #endregion
            }

            catch (Exception)
            {
            }
            return calcLnDues;
        }
        public async Task<double> Raise_Curr_Int_Demand(decimal loanId, double _socAmt, double _fedAmt, DateTime _fromDate, DateTime _toDate)
        {
            /// _socAmt may be nonODSocAmt or socOS
            /// _fedAmt may be nonODFedAmt or fedOS
            double _intCalc = 0;
            DateTime _intFromDateTmp;
            List<Loan_Disb> disbList = new List<Loan_Disb>();
            try
            {
                disbList = await GetLoanDisbursementList(loanId, _fromDate, _toDate);

                _intFromDateTmp = _fromDate;
                foreach (var disb in disbList)
                {
                    _intCalc += Calc_Int_OnVariable_ROI(_socAmt, loanId, _intFromDateTmp, disb.Disb_Date, "S");
                    _intCalc += Calc_Int_OnVariable_ROI(_fedAmt, loanId, _intFromDateTmp, disb.Disb_Date, "F");

                    if (_intFromDateTmp > (DateTime)disb.Disb_Date)
                    {
                        _socAmt += disb.SocDisb_Amt;
                        _fedAmt += disb.Reim_Amt;
                    }
                    _intFromDateTmp = (DateTime)disb.Disb_Date;
                }
                _intCalc += Calc_Int_OnVariable_ROI(_socAmt, loanId, _intFromDateTmp, _toDate.Date, "S");
                _intCalc += Calc_Int_OnVariable_ROI(_fedAmt, loanId, _intFromDateTmp, _toDate.Date, "F");
            }
            catch (Exception)
            {
                _intCalc = 0;
            }
            return _intCalc;
        }
        public double CalculatePrincipalDemandHSIS_ForDCB(decimal LoanId, DateTime toDate)
        {
            int Inst_Type = 0, Period = 0;
            double Inst_Amt = 0, DisbAmt = 0, PrlColl = 0, TotalPrlDem = 0, InterestCalculatAmt = 0;
            DateTime? FirstPrl_DueDate;
            DateTime _maxDueDate, _maxIntCalcDate;
            double _loanOS = 0, _prlDemand = 0, _socDisbAmt = 0, _fedDisbAmt = 0, _nonODPrl = 0, _nonODSocAmt = 0, _nonODFedAmt = 0, _socOS = 0, _fedOS = 0, _oneMonthIntCalc = 0;
            DateTime _intFromDateTmp;
            DateTime? LastDueDate;
            LoanDetailsHL lnDetails = new LoanDetailsHL();
            try
            {
                #region Calculate Principal Demand
                lnDetails = GetLoanDetailsHL(LoanId);

                if (lnDetails == null)
                {
                    return 0;
                }
                if (lnDetails.Due_Date >= toDate.Date)
                {
                    return 0;
                }

                Inst_Type = lnDetails.Inst_Type;
                Period = lnDetails.Prl_Prd;
                Inst_Amt = lnDetails.Inst_Amt;
                DisbAmt = lnDetails.Disb_Amt;
                PrlColl = lnDetails.PrlColl_Amt;
                TotalPrlDem = lnDetails.Prl_Dem + lnDetails.Prl_DemCurrent;
                InterestCalculatAmt = lnDetails.IntCalc_AmtCurrent;
                FirstPrl_DueDate = lnDetails.FirstPrl_DueDate;
                if (lnDetails.Due_Date != null)
                    _maxDueDate = (DateTime)lnDetails.Due_Date;
                else
                    _maxDueDate = lnDetails.FirstInt_DueDate;
                if (lnDetails.IntCalc_DateCurrent != null)
                    _maxIntCalcDate = (DateTime)lnDetails.IntCalc_DateCurrent;
                else
                    _maxIntCalcDate = lnDetails.Disb_Date;
                _loanOS = lnDetails.Disb_Amt - lnDetails.PrlColl_Amt;
                if (FirstPrl_DueDate != null)
                    LastDueDate = ((DateTime)FirstPrl_DueDate).AddMonths(Period);
                else
                    LastDueDate = null;

                if (!GetSocDisbAmt_And_FedDisAmt(LoanId, toDate.Date, out _socDisbAmt, out _fedDisbAmt))
                {
                    return 0;
                }


                if (!Get_NonOD_And_OS_Soc_Fed(_socDisbAmt, _fedDisbAmt, PrlColl, TotalPrlDem, out _nonODSocAmt, out _nonODFedAmt, out _socOS, out _fedOS))
                {
                    return 0;
                }

                _nonODPrl = DisbAmt - PrlColl;
                if (_nonODPrl < 0)
                    _nonODPrl = 0;
                _loanOS = DisbAmt - PrlColl;

                /// calculate current principal demand
                if (Inst_Type == 1) /// Fixed principal
                {
                    _prlDemand = Inst_Amt;
                }

                _intFromDateTmp = _maxIntCalcDate;
                if (Inst_Type == 2) /// equated instalment
                {
                    //_oneMonthIntCalc = Calc_Int_OnVariable_ROI(_nonODSocAmt, LoanId, Utilities.AddMonths(_maxDueDate, -1), _maxDueDate, "S");
                    _oneMonthIntCalc = Calc_Int_OnVariable_ROI(_nonODSocAmt, LoanId, Utilities.AddMonths(toDate, -1), toDate, "S");

                    _prlDemand = Inst_Amt - _oneMonthIntCalc;
                    if (InterestCalculatAmt >= _oneMonthIntCalc)
                        _prlDemand = Inst_Amt - InterestCalculatAmt;
                    else
                        _prlDemand = Inst_Amt - _oneMonthIntCalc;
                }

                /// verify for current prl demand for both fixed principal and equated instalement 
                if (FirstPrl_DueDate != null)
                {
                    if (toDate.Date < FirstPrl_DueDate)
                        _prlDemand = 0;
                }
                else
                    _prlDemand = 0;

                /// if due date is greater thanlast due date then entire outstanding  will become demand
                if (LastDueDate != null)
                {
                    if (_maxDueDate >= LastDueDate)
                        _prlDemand = DisbAmt - TotalPrlDem; // lnDetails.Prl_Sched;
                }

                /// if demand is greater than non-od demand then demand will be non-od demand
                if (PrlColl >= _prlDemand) /// lnDetails.Prl_Sched
                {
                    if (_prlDemand >= DisbAmt - PrlColl)
                        _prlDemand = DisbAmt - PrlColl;
                }
                else
                    if (_prlDemand >= DisbAmt - TotalPrlDem)   ///  lnDetails.Prl_Sched
                    _prlDemand = DisbAmt - TotalPrlDem; /// lnDetails.Prl_Sched;

                if (_prlDemand < 0) _prlDemand = 0;

                if (_prlDemand > _loanOS)
                    _prlDemand = _loanOS;
                #endregion
            }
            catch (Exception)
            {
            }
            return _prlDemand;
        }
        public async Task<List<Loan_Disb>> GetLoanDisbursementList(decimal LoanId, DateTime FromDate, DateTime ToDate)
        {
            List<Loan_Disb> disbList = new List<Loan_Disb>();
            try
            {
                disbList = await CSISContext.Loan_Disb
            .Where(x => x.Loan_Id == LoanId &&
                        x.Disb_Date >= FromDate &&
                        x.Disb_Date <= ToDate &&
                        x.LoanDisb_Delete == false)
                .ToListAsync();
            }
            catch (Exception)
            {
            }
            return disbList;
        }
        public LoanDetailsHL GetLoanDetailsHL(decimal loanId)
        {
            LoanDetailsHL loanDetails = new LoanDetailsHL();
            string sql = "";
            try
            {
                sql = @"SELECT Loan_Master.Loan_id, 
                        Loan_Master.Loan_No,
                        Loan_Master.Mem_Id, 
                        Loan_Master.FirstPrl_DueDate,
                        Loan_Master.Prl_Prd,
                        Loan_Master.FirstInt_DueDate, 
                        Max(Loan_Trn.Trn_Date) AS Trn_Date,
                        Sum(Loan_Trn.PrlColl_Amt) AS PrlColl_Amt, 
                        Sum(Loan_Trn.Prl_Sched) AS Prl_Sched, 
                        Sum(Loan_Trn.Prl_Dem) AS Prl_Dem, 
                        Min(Loan_Trn.Disb_Date) AS Disb_Date,
                        Sum(Loan_Trn.Disb_Amt) as Disb_Amt,
                        Max(Loan_Trn.Due_Date) AS Due_Date, 
                        Max(Loan_Trn.IntCalc_Date) AS IntCalc_Date,
                        Sum(Loan_Trn.IntCalc_Amt) AS IntCalc_Amt,
                        Sum(Loan_Trn.IntColl_Amt) AS IntColl_Amt,
                        Sum(Loan_Trn.PICalc_Amt) AS PICalc_Amt,
                        Max(Loan_Trn.PICalc_Date) AS PICalc_Date,
                        Sum(Loan_Trn.PIColl_Amt) AS PIColl_Amt,
                        Sum(Loan_Trn.IODCalc_Amt) AS IODCalc_Amt,
                        Max(Loan_Trn.IODCalc_Date) AS IODCalc_Date,
                        Sum(Loan_Trn.IODColl_Amt) AS IODColl_Amt,
                        Loan_Master.Inst_Amt, 
                        Loan_Schemes.Inst_Type, 
                        Loan_Schemes.Dem_Frequency, 
                        Loan_Schemes.Int_Frequency,
                        Loan_Schemes.Int_Application, 
                        Loan_Schemes.PI_Application, 
                        Loan_Schemes.IOD_Application,
                        Loan_Schemes.Adv_Prl_Application,
                        Loan_Schemes.PrlLed_Id,
                        Loan_Schemes.IntLed_Id,
                        Loan_Schemes.PILed_Id,
                        Loan_Schemes.IODLed_Id,
                        Loan_Schemes.Scheme_Name
                        FROM(Loan_Trn INNER JOIN Loan_Master ON Loan_Trn.Loan_id = Loan_Master.Loan_id) INNER JOIN Loan_Schemes ON Loan_Master.Scheme_Id = Loan_Schemes.Scheme_Id
                        WHERE Loan_Trn.TrnTr_Delete = 0 AND Loan_Master.Loan_Delete = 0
                        GROUP BY Loan_Master.Loan_id, Loan_Master.Loan_No,Loan_Master.Mem_Id, Loan_Master.FirstPrl_DueDate,Loan_Master.Prl_Prd,Loan_Master.FirstInt_DueDate, Loan_Master.Inst_Amt, Loan_Schemes.Inst_Type, 
                        Loan_Schemes.Dem_Frequency, Loan_Schemes.Int_Frequency,Loan_Schemes.Int_Application, Loan_Schemes.PI_Application, Loan_Schemes.IOD_Application,Loan_Schemes.Adv_Prl_Application,
                        Loan_Schemes.PrlLed_Id,Loan_Schemes.IntLed_Id,Loan_Schemes.PILed_Id,Loan_Schemes.IODLed_Id,Loan_Schemes.Scheme_Name
                        Having(Sum([Loan_Trn].[Disb_Amt]) - Sum([Loan_Trn].[PrlColl_Amt]) > 0 OR Sum(Loan_Trn.IntCalc_Amt) -Sum(Loan_Trn.IntColl_Amt) > 0) 
                        AND Loan_Master.Loan_id = @loanId";
                var loanDetailsTmp =  (CSISContext.Database.SqlQueryRaw<LoanDetailsHL>(sql
                    , new NpgsqlParameter("@loanId", loanId))).FirstOrDefault();
                if (loanDetailsTmp != null) loanDetails = loanDetailsTmp;
            }
            catch (Exception)
            {
            }
            return loanDetails;
        }
        public double Calc_Int_OnVariable_ROI(double amt, decimal loanId, DateTime FromDate, DateTime ToDate, string Agency)
        {
            double roi = 0;
            DateTime tmpToDate;
            List<RateOfInterestVM> roilist = new List<RateOfInterestVM>();
            double intCalcAmt = 0;
            roi = CSISContext.Loan_Roi.Where(x => x.Loan_Id == loanId && x.Roi_Wef <= FromDate && x.Agency == Agency).Select(x => x.Roi).FirstOrDefault();
            //roi = GetLoanROI(loanid, FromDate, Agency);
            roilist = CSISContext.Loan_Roi
                     .Where(lr => lr.Loan_Id == loanId
                     && lr.Agency == Agency
                     && lr.Roi_Wef >= FromDate
                     && lr.Roi_Wef <= ToDate
                     && lr.Loanroi_Delete == false)
            .OrderBy(lr => lr.Roi_Wef)
            .Select(lr => new RateOfInterestVM
            {
                Roi = lr.Roi,
                Pi = lr.Pi,
                Roi_Wef = (DateTime)lr.Roi_Wef
            })
            .ToList();
            //roilist = GetLoanROI(loanid, FromDate, ToDate, Agency);
            foreach (RateOfInterestVM single in roilist)
            {
                tmpToDate = single.Roi_Wef;
                intCalcAmt += Utilities.Calculate_Interest(amt, roi, (int)(tmpToDate - FromDate).TotalDays);
                roi = single.Roi;
                FromDate = single.Roi_Wef;
            }
            intCalcAmt += Utilities.Calculate_Interest(amt, roi, (int)(ToDate - FromDate).TotalDays);
            return intCalcAmt;
        }
        public double Calc_PI_OnVariable_ROI(decimal loanId, DateTime FromDate, DateTime ToDate, double Amount, string Agency)
        {
            DateTime tmpToDate;
            double pi = 0;
            List<RateOfInterestVM> roilist = new List<RateOfInterestVM>();
            double intCalcAmt = 0;
            pi = CSISContext.Loan_Roi.Where(x => x.Loan_Id == loanId && x.Roi_Wef <= FromDate && x.Agency == Agency).Select(x => x.Pi).FirstOrDefault();
          
            roilist = CSISContext.Loan_Roi
                     .Where(lr => lr.Loan_Id == loanId
                     && lr.Agency == Agency
                     && lr.Roi_Wef >= FromDate
                     && lr.Roi_Wef <= ToDate
                     && lr.Loanroi_Delete == false)
            .OrderBy(lr => lr.Roi_Wef)
            .Select(lr => new RateOfInterestVM
            {
                Roi = lr.Roi,
                Pi = lr.Pi,
                Roi_Wef = (DateTime)lr.Roi_Wef
            })
            .ToList();

            
            foreach (RateOfInterestVM single in roilist)
            {
                tmpToDate = single.Roi_Wef;
                intCalcAmt += Utilities.Calculate_Interest(Amount, pi, (int)(tmpToDate - FromDate).TotalDays);
                pi = single.Pi;
                FromDate = single.Roi_Wef;
            }
            intCalcAmt += Utilities.Calculate_Interest(Amount, pi, (int)(ToDate - FromDate).TotalDays);
            return intCalcAmt;
        }
        public bool GetSocDisbAmt_And_FedDisAmt(decimal loanId, DateTime disbDateUpto,  out double _socDisbAmt, out double _fedDisAmt)
        {
            bool result = true;
            _socDisbAmt = 0; _fedDisAmt = 0; 
            try
            {
                double? socAmt = CSISContext.Database.SqlQueryRaw<double>(
                    @"Select sum(SocDisb_Amt) as SocDisAmt 
                    from Loan_Disb where LoanDisb_Delete = 0 AND Loan_id = @loanId
                    AND Disb_Date <= @disbDateUpto"
                    , new NpgsqlParameter("@loanId", loanId)
                    , new NpgsqlParameter("@disbDateUpto", disbDateUpto)).FirstOrDefault();
                double.TryParse(socAmt.ToString(), out _socDisbAmt);
                double? fedAmt = CSISContext.Database.SqlQueryRaw<double>(
                    @"Select sum(Reim_Amt) as FedDisAmt 
                    from Loan_Disb where LoanDisb_Delete = 0 AND Loan_id = @loanId
                    AND Disb_Date <= @disbDateUpto"
                    , new NpgsqlParameter("@loanId", loanId)
                    , new NpgsqlParameter("@disbDateUpto", disbDateUpto)).FirstOrDefault();
                double.TryParse(fedAmt.ToString(), out _fedDisAmt);
            }
            catch (Exception)
            {
                result = false;
            }
            return result;
        }
        public bool Get_NonOD_And_OS_Soc_Fed(double _socDisbAmt, double _fedDisbAmt, double PrlColl, double PrlDemand, out double _nonODSocAmt, out double _nonODFedAmt, out double _socOS, out double _fedOS)
        {
            bool result = true;
            _nonODSocAmt = 0; _nonODFedAmt = 0; _socOS = 0; _fedOS = 0;
            double _prlCollOrPrlDem = 0;
            try
            {
                #region Get _nonODPrl and os for both soc disb and fed disb
                if (PrlColl >= PrlDemand)
                    _prlCollOrPrlDem = PrlColl;
                else
                    _prlCollOrPrlDem = PrlDemand;

                if (_socDisbAmt > 0)
                {
                    if (_prlCollOrPrlDem > _socDisbAmt)
                    {
                        _nonODSocAmt = 0;
                        _prlCollOrPrlDem -= _socDisbAmt;

                    }
                    else
                    {
                        _nonODSocAmt = _socDisbAmt - _prlCollOrPrlDem;
                        _prlCollOrPrlDem = 0;
                    }
                }
                else
                    _nonODSocAmt = 0;

                /// get non-od prl for fed
                if (_fedDisbAmt > 0)
                {
                    if (_prlCollOrPrlDem >= _fedDisbAmt)
                    {
                        _nonODFedAmt = 0;
                        _prlCollOrPrlDem -= _fedDisbAmt;
                    }
                    else
                    {
                        _nonODFedAmt = _fedDisbAmt - _prlCollOrPrlDem;
                        _prlCollOrPrlDem = 0;
                    }
                }
                else
                    _nonODFedAmt = 0;

                /// get os for soc
                _prlCollOrPrlDem = PrlColl;
                if (_socDisbAmt > 0)
                {
                    if (_prlCollOrPrlDem >= _socDisbAmt)
                    {
                        _socOS = 0;
                        _prlCollOrPrlDem -= _socDisbAmt;
                    }
                    else
                    {
                        _socOS = _socDisbAmt - _prlCollOrPrlDem;
                        _prlCollOrPrlDem = 0;
                    }
                }
                else
                    _socOS = 0;
                /// get os for fed
                if (_fedDisbAmt > 0)
                {
                    if (_prlCollOrPrlDem >= _fedDisbAmt)
                    {
                        _fedOS = 0;
                        _prlCollOrPrlDem -= _fedDisbAmt;
                    }
                    else
                    {
                        _fedOS = _fedDisbAmt - _prlCollOrPrlDem;
                        _prlCollOrPrlDem = 0;
                    }
                }
                else
                    _fedOS = 0;
                #endregion
            }
            catch (Exception)
            {
                result = false;
            }
            return result;
        }
        public bool Get_PIIOD_ForNonDemandLoans(decimal loanId, DateTime dueDate, DateTime? maxPiCalcDate, DateTime piToDate, int piApplication, int iodApplication, double prlOD, double intOD,  out double piCalc, out double iodCalc)
        {
            bool result = true;
            piCalc = 0; iodCalc = 0;
            DateTime dueDateMinusOneMonth;

            try
            {
                if (dueDate > maxPiCalcDate)
                {
                    dueDateMinusOneMonth = dueDate.AddMonths(-1);
                    if (maxPiCalcDate == null) maxPiCalcDate = dueDateMinusOneMonth;
                    LoanDetailsHL lnDues = new LoanDetailsHL();
                    lnDues = CSISContext.Database.SqlQueryRaw<LoanDetailsHL>(
                        @"with Db1
                        AS
                        (
                        SELECT Sum(Prl_Dem) AS PrlDem,
                        0 AS IntCalc,
                        0 AS PrlColl,
                        0 AS IntColl
                        From Loan_Trn WHERE Loan_Id = @loanId AND Due_Date <@dueDate
                        AND TrnTr_Delete = 0
                        UNION ALL
                        SELECT 
                        0 AS PrlDem,
                        Sum(IntCalc_Amt) AS IntCalc,
                        0 AS PrlColl,
                        0 AS IntColl
                        From Loan_Trn WHERE Loan_Id = @loanId AND IntCalc_Date <=@dueDateMinusOneMonth
                        AND TrnTr_Delete = 0
                        UNION ALL
                        SELECT 0 AS PrlDem,
                        0 AS IntCalc,
                        Sum(PrlColl_Amt) AS PrlColl, 
                        Sum(IntColl_Amt) AS IntColl_Amt 
                        From Loan_Trn WHERE Loan_Id = @loanId
                        AND Trn_Date <=@dueDate AND TrnTr_Delete = 0
                        )
                        SELECT Sum(PrlDem) As Prl_Dem, Sum(IntCalc) AS intCalc_Amt, Sum(PrlColl) AS PrlColl_Amt, Sum(IntColl) as IntColl_Amt FROM Db1"
                        , new NpgsqlParameter("@loanId", loanId)
                        , new NpgsqlParameter("@dueDate", dueDate)
                        , new NpgsqlParameter("@dueDateMinusOneMonth", dueDateMinusOneMonth)).First();
                    if (lnDues != null)
                    {
                        prlOD = lnDues.Prl_Dem - lnDues.PrlColl_Amt;
                        intOD = lnDues.IntCalc_Amt - lnDues.IntColl_Amt;
                        if (prlOD < 0) prlOD = 0;
                        if (intOD < 0) intOD = 0;
                    }

                    double _socDisbAmtTmp = CSISContext.Database.SqlQueryRaw<double>(
                        @"select sum(SocDisb_Amt) - Sum(Reim_Amt) AS DisbAmt from Loan_Disb where loan_Id = @loanId AND Disb_Date <=@dueDate and LoanDisb_Delete = 0"
                        , new NpgsqlParameter("@loanId", loanId)
                        , new NpgsqlParameter("@duedate", dueDate)).FirstOrDefault();

                    double.TryParse(_socDisbAmtTmp.ToString(), out double _socDisbAmt);

                    #region Calculation of Penal Interest
                    switch (piApplication)
                    {
                        case 1: /// no pi
                            piCalc = 0;
                            break;
                        case 2:
                            if (prlOD > 0)
                            {
                                if (_socDisbAmt > 0)
                                {
                                    if (maxPiCalcDate >= dueDateMinusOneMonth)
                                        piCalc = Calc_PI_OnVariable_ROI(loanId, (DateTime)maxPiCalcDate, piToDate, prlOD, "S");
                                    else
                                        piCalc = Calc_PI_OnVariable_ROI(loanId, dueDateMinusOneMonth, piToDate, prlOD, "S");
                                }
                                else
                                {
                                    if (maxPiCalcDate >= dueDateMinusOneMonth)
                                        piCalc = Calc_PI_OnVariable_ROI(loanId, (DateTime)maxPiCalcDate, piToDate, prlOD, "F");
                                    else
                                        piCalc = Calc_PI_OnVariable_ROI(loanId, dueDateMinusOneMonth, piToDate, prlOD, "F");
                                }
                            }
                            else
                            {
                                piCalc = 0;
                            }
                            break;
                        case 3:
                            if (prlOD + intOD > 0)
                            {
                                if (_socDisbAmt > 0)
                                {
                                    if (maxPiCalcDate >= dueDateMinusOneMonth)
                                        piCalc = Calc_PI_OnVariable_ROI(loanId, (DateTime)maxPiCalcDate, piToDate, prlOD + intOD, "S");
                                    else
                                        piCalc = Calc_PI_OnVariable_ROI(loanId, dueDateMinusOneMonth, piToDate, prlOD + intOD, "S");
                                }
                                else
                                {
                                    if (maxPiCalcDate >= dueDateMinusOneMonth)
                                        piCalc = Calc_PI_OnVariable_ROI(loanId, (DateTime)maxPiCalcDate, piToDate, prlOD, "F");
                                    else
                                        piCalc = Calc_PI_OnVariable_ROI(loanId, dueDateMinusOneMonth, piToDate, prlOD, "F");
                                }
                            }
                            else
                            {
                                piCalc = 0;
                            }
                            break;
                    }
                    #endregion

                    #region Calculation of IOD
                    switch (iodApplication)
                    {
                        case 1: /// no iod
                            iodCalc = 0;
                            break;
                        case 2: /// on prl od
                            if (prlOD > 0)
                            {
                                if (_socDisbAmt > 0)
                                {
                                    if (maxPiCalcDate >= dueDateMinusOneMonth)
                                        iodCalc = Calc_Int_OnVariable_ROI(prlOD, loanId, (DateTime)maxPiCalcDate, piToDate, "S");
                                    else
                                        iodCalc = Calc_Int_OnVariable_ROI(prlOD, loanId, dueDateMinusOneMonth, piToDate, "S");
                                }
                                else
                                {
                                    if (maxPiCalcDate >= dueDateMinusOneMonth)
                                        iodCalc = Calc_Int_OnVariable_ROI(prlOD, loanId, (DateTime)maxPiCalcDate, piToDate, "F");
                                    else
                                        iodCalc = Calc_Int_OnVariable_ROI(prlOD, loanId, dueDateMinusOneMonth, piToDate, "F");
                                }
                            }
                            else
                            {
                                iodCalc = 0;
                            }
                            break;
                        case 3:  /// on prl od + int od
                            if (prlOD + intOD > 0)
                            {
                                if (_socDisbAmt > 0)
                                {
                                    if (maxPiCalcDate >= dueDateMinusOneMonth)
                                        iodCalc = Calc_Int_OnVariable_ROI(prlOD + intOD, loanId, (DateTime)maxPiCalcDate, piToDate, "S");
                                    else
                                        iodCalc = Calc_Int_OnVariable_ROI(prlOD + intOD, loanId, dueDateMinusOneMonth, piToDate, "S");
                                }
                                else
                                {
                                    if (maxPiCalcDate >= dueDateMinusOneMonth)
                                        iodCalc = Calc_Int_OnVariable_ROI(prlOD + intOD, loanId, (DateTime)maxPiCalcDate, piToDate, "F");
                                    else
                                        iodCalc = Calc_Int_OnVariable_ROI(prlOD + intOD, loanId, dueDateMinusOneMonth, piToDate, "F");
                                }
                            }
                            else
                            {
                                iodCalc = 0;
                            }
                            break;
                    }
                    #endregion
                }
                else
                {
                    piCalc = 0;
                    iodCalc = 0;
                }
            }
            catch (Exception)
            {
                result = false;
            }
            return result;
        }
        #endregion

        
    }
}
