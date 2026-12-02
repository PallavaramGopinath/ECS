using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infin8.Coapp.Repository
{
    public class DashboardMemberRepository : Repository<MemberDashBoardAccountsDto>, IDashboardMemberRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public DashboardMemberRepository(CSISContext context) : base(context)
        {

        }
        public List<MemberDashBoardAccountsDto> GetMemberDashBoardAccounts_old(decimal id, DateTime fromDate, DateTime toDate)
        {
            List<MemberDashBoardAccountsDto> membersAccountsList = new List<MemberDashBoardAccountsDto>();
            try
            {
                membersAccountsList = CSISContext.Database.SqlQueryRaw<MemberDashBoardAccountsDto>(
                    @"With Db1
                        AS (
						SELECT 'Share Capital' AS Led_Name, Mem_Trn.Trn_Type, Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) AS OB, 0 AS Rpt_Amt, 0 AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE  AND Mem_Trn.Trn_Date < @fromDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type = 3
                        UNION ALL
                        SELECT 'SB Account' AS Led_Name, Mem_Trn.Trn_Type, Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) AS OB, 0 AS Rpt_Amt, 0 AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE  AND Mem_Trn.Trn_Date < @fromDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type = 7
						UNION ALL
						SELECT 'Suspense Creditor' AS Led_Name, Mem_Trn.Trn_Type, Sum(Mem_Trn.Rpt_Amt) - Sum(Mem_Trn.Pmt_Amt) AS OB, 0 AS Rpt_Amt, 0 AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE AND Mem_Trn.Trn_Date < @fromDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type in( 2,6)
						UNION ALL
						SELECT 'Suspense Debtor' AS Led_Name, Mem_Trn.Trn_Type,  Sum(Mem_Trn.Pmt_Amt) - Sum(Mem_Trn.Rpt_Amt) AS OB, 0 AS Rpt_Amt, 0 AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE  AND Mem_Trn.Trn_Date < @fromDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type in( 1,5)
						UNION ALL
                        SELECT 'Interest on Suspense Creditor' AS Led_Name, Mem_Trn.Trn_Type,  Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) AS OB,0 AS Rpt_Amt, 0 AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE  AND Mem_Trn.Trn_Date < @fromDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type in( 2,6)
                        UNION ALL
                        SELECT 'Dividend' AS Led_Name, Mem_Trn.Trn_Type, Sum(Mem_Trn.IntCalc_Amt) - Sum(Mem_Trn.IntPaid_Amt) AS OB,0 AS Rpt_Amt, 0 AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE AND Mem_Trn.Trn_Date < @fromDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type = 3
						UNION ALL
						SELECT 'Share Capital' AS Led_Name, Mem_Trn.Trn_Type, 0 AS OB, Sum(Mem_Trn.Rpt_Amt) AS Rpt_Amt, Sum(Mem_Trn.Pmt_Amt) AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE  AND Mem_Trn.Trn_Date BETWEEN  @fromDate AND @toDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type = 3
						UNION ALL
                        SELECT 'SB Account' AS Led_Name, Mem_Trn.Trn_Type, 0 AS OB, Sum(Mem_Trn.Rpt_Amt) AS Rpt_Amt, Sum(Mem_Trn.Pmt_Amt) AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE  AND Mem_Trn.Trn_Date BETWEEN  @fromDate AND @toDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type = 7
						UNION ALL
						SELECT 'Suspense Creditor' AS Led_Name, Mem_Trn.Trn_Type, 0 AS OB, Sum(Mem_Trn.Rpt_Amt) AS Rpt_Amt, Sum(Mem_Trn.Pmt_Amt) AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE  AND Mem_Trn.Trn_Date BETWEEN  @fromDate AND @toDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type in( 2,6)
						UNION ALL
						SELECT 'Suspense Debtor' AS Led_Name, Mem_Trn.Trn_Type, 0 AS OB, Sum(Mem_Trn.Rpt_Amt) AS Rpt_Amt, Sum(Mem_Trn.Pmt_Amt) AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE  AND Mem_Trn.Trn_Date BETWEEN  @fromDate AND @toDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type in( 1,5)
						UNION ALL
                        SELECT 'Interest on Suspense Creditor' AS Led_Name, Mem_Trn.Trn_Type,  0 AS OB,Sum(Mem_Trn.IntCalc_Amt) AS Rpt_Amt, Sum(Mem_Trn.IntPaid_Amt) AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE  AND Mem_Trn.Trn_Date BETWEEN  @fromDate AND @toDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type in( 2,6)
                        UNION ALL
                        SELECT 'Dividend' AS Led_Name, Mem_Trn.Trn_Type,0 AS OB, Sum(Mem_Trn.IntCalc_Amt) AS Rpt_Amt, Sum(Mem_Trn.IntPaid_Amt) AS Pmt_Amt
                        FROM Mem_Trn INNER JOIN
                            mem_master ON Mem_Trn.mem_id = mem_master.mem_id 
                        WHERE Mem_Trn.mem_id = @memId AND Mem_Trn.MemTrn_Delete = FALSE AND Mem_Trn.Trn_Date BETWEEN  @fromDate AND @toDate
                        GROUP BY  Mem_Trn.Trn_Type
						HAVING Mem_Trn.Trn_Type = 3
                        )
                        SELECT Led_Name, Trn_Type, Sum(OB) AS OB, Sum(Rpt_Amt) AS Rpt_Amt, Sum(Pmt_Amt) AS Pmt_Amt FROM Db1
                        GROUP BY Led_Name, Trn_Type 
						ORDER BY Trn_Type desc"
                        , new NpgsqlParameter("@memId", id)
                        , new NpgsqlParameter("@fromDate", fromDate)
                        , new NpgsqlParameter("@toDate", toDate)).ToList();
            }
            catch (Exception)
            {
                throw;
            }
            return membersAccountsList;
        }

        public List<MemberDashBoardAccountsDto> DashboardAccounts(decimal id, DateTime fromDate, DateTime toDate, string brCode)
        {
            var totals = (from t in CSISContext.Mem_Trn
                          where t.Mem_Id == id && t.BrCode == brCode && !t.MemTrn_Delete && t.Voc_Status == "V"
                              && t.Trn_Date.Date <= toDate && (t.Trn_Type >= 1 && t.Trn_Type <= 7 && t.Trn_Type != 4)
                          group t by t.Trn_Type into g
                          orderby g.Key
                          select new
                          {
                              Type = g.Key,
                              Opening = g.Sum(t => t.Trn_Date < fromDate ? t.Rpt_Amt - t.Pmt_Amt : 0),
                              Receipts = g.Sum(t => t.Trn_Date >= fromDate ? t.Rpt_Amt : 0),
                              Payments = g.Sum(t => t.Trn_Date >= fromDate ? t.Pmt_Amt : 0),
                              InterestOpening = g.Sum(t => t.Trn_Date < fromDate ? t.IntCalc_Amt - t.IntPaid_Amt : 0),
                              Calculated = g.Sum(t => t.Trn_Date >= fromDate ? t.IntCalc_Amt : 0),
                              Paid = g.Sum(t => t.Trn_Date >= fromDate ? t.IntPaid_Amt : 0)
                          }).ToList();

            List<MemberDashBoardAccountsDto> accounts = [];
            foreach (var t in totals)
            {
                var name = t.Type switch
                {
                    1 => "Member suspense debtor", 2 => "Member suspense creditor", 3 => "Share capital",
                    5 => "Staff suspense debtor", 6 => "Staff suspense creditor", _ => "Savings bank"
                };
                int direction = t.Type is 1 or 5 ? -1 : 1;
                Add(name, t.Opening * direction, t.Receipts, t.Payments, direction);
                if (t.Type is 2 or 3 or 6)
                    Add(t.Type == 3 ? "Dividend" : $"Interest on {name.ToLowerInvariant()}", t.InterestOpening, t.Calculated, t.Paid, 1);

                void Add(string label, double opening, double receipts, double payments, int sign)
                {
                    if (opening == 0 && receipts == 0 && payments == 0) return;
                    accounts.Add(new MemberDashBoardAccountsDto { Trn_Type = t.Type, Led_Name = label,
                        OB = opening, Rpt_Amt = receipts, Pmt_Amt = payments, CB = opening + sign * (receipts - payments) });
                }
            }
            return accounts;
        }

        public async Task<List<MemberDashBoardLoans>> GetMemberDashBoardLoans(decimal memId, DateTime fromDate, DateTime toDate, string brCode)
        {
            // As in TSIS, list loans with activity in the period and carry their earlier entries into the balances.
            var loans = await (from m in CSISContext.Loan_Master
                join t in CSISContext.Loan_Trn on m.Loan_Id equals t.Loan_Id
                join s in CSISContext.Loan_Schemes on m.Scheme_Id equals s.Scheme_Id
                where m.Mem_Id == memId && m.BrCode == brCode && !m.Loan_Delete && m.Voc_Status == "V"
                    && t.BrCode == brCode && !t.TrnTr_Delete && t.Voc_Status == "V" && t.Trn_Date.Date <= toDate && s.BrCode == brCode
                group t by new { m.Mem_Id, m.Loan_Id, m.Loan_No, m.Scheme_Id, s.Scheme_Name, m.San_Amt, m.San_Date, m.Loan_Type } into g
                where g.Max(t => t.Trn_Date) >= fromDate
                orderby g.Key.Scheme_Id, g.Key.Loan_No
                select new MemberDashBoardLoans {
                    Mem_Id = memId, Loan_Id = g.Key.Loan_Id, Loan_No = g.Key.Loan_No, Scheme_Id = g.Key.Scheme_Id,
                    Scheme_Name = g.Key.Scheme_Name, San_Amt = g.Key.San_Amt, San_Date = g.Key.San_Date, Loan_Type = g.Key.Loan_Type,
                    Disb_Amt = g.Sum(t => t.Disb_Amt), PrlOS = g.Sum(t => t.Disb_Amt - t.PrlColl_Amt),
                    PrlOD = Math.Max(0, g.Sum(t => t.Prl_Dem - t.PrlColl_Amt)), IntOD = g.Sum(t => t.IntCalc_Amt - t.IntColl_Amt),
                    IODBal = g.Sum(t => t.IODCalc_Amt - t.IODColl_Amt), PIBal = g.Sum(t => t.PICalc_Amt - t.PIColl_Amt),
                    Due_Date = (g.Max(t => t.Due_Date) ?? g.Max(t => t.IntCalc_Date)).HasValue
                        ? (g.Max(t => t.Due_Date) ?? g.Max(t => t.IntCalc_Date)).GetValueOrDefault().ToString("dd/MM/yyyy") : null
                }).ToListAsync();
            foreach (var loan in loans)
            {
                loan.IsLoanClosed = loan.PrlOS <= 0 && loan.IntOD <= 0 && loan.IODBal <= 0 && loan.PIBal <= 0;
            }
            return loans;
        }

        public async Task<List<MemberDashBoardTD>> GetMemberDashBoardTDs(decimal memId, DateTime fromDate, DateTime toDate, string brCode)
        {
            return await (from m in CSISContext.TermDeposit_Master
                join t in CSISContext.TermDeposit_Trn on m.TD_Id equals t.TD_Id
                join s in CSISContext.TermDeposit_Schemes on m.TDScheme_Id equals s.TDScheme_Id
                where m.Mem_Id == memId && m.BrCode == brCode && !m.TD_Delete && m.Voc_Status == "V"
                    && t.BrCode == brCode && !t.TD_Delete && t.Voc_Status == "V" && t.Trn_Date.Date <= toDate && s.BrCode == brCode
                group t by new { m.TD_Id, m.TDScheme_Id, s.TDScheme_Name, s.TDSchemeType, m.TD_No, m.TDH_Name,
                    m.ValueDate, m.PeriodInMonths, m.PeriodInDays, m.RateOfInterest, m.AccountClosed, m.MaturityDate, m.MaturityAmount } into g
                where g.Max(t => t.Trn_Date) >= fromDate
                orderby g.Key.TDScheme_Id, g.Key.TD_No
                select new MemberDashBoardTD {
                    Mem_Id = memId, TD_Id = g.Key.TD_Id, TDScheme_Id = g.Key.TDScheme_Id, TDScheme_Name = g.Key.TDScheme_Name,
                    SchemeType = g.Key.TDSchemeType, TD_No = g.Key.TD_No, TDH_Name = g.Key.TDH_Name,
                    PeriodInMonths = g.Key.PeriodInMonths, PeriodInDays = g.Key.PeriodInDays, RateOfInterest = g.Key.RateOfInterest,
                    AccountClosed = g.Key.AccountClosed, ValueDate = g.Key.ValueDate.ToString("dd/MM/yyyy"),
                    MaturityDate = g.Key.MaturityDate.ToString("dd/MM/yyyy"), MaturityAmount = g.Key.MaturityAmount,
                    TDAmt = g.Sum(t => t.DepositReceiptAmount), IntCalc = g.Sum(t => t.InterestCalculatedAmount),
                    IntPaid = g.Sum(t => t.InterestPaidAmount), IntCalcDate = g.Max(t => t.InterestAppliedDate).HasValue
                        ? g.Max(t => t.InterestAppliedDate).GetValueOrDefault().ToString("dd/MM/yyyy") : null
                }).ToListAsync();
        }

        public async Task<MemberDetailsVM2> GetMemberDataDashBoard(decimal memId, string brCode)
        {
            return await (from m in CSISContext.mem_master
                where m.mem_id == memId && m.brcode == brCode && !m.memberdelete
                join b in CSISContext.Bank_Master.Where(b => !b.Bank_Delete) on m.bankname equals b.Bank_ShortName into banks
                from b in banks.DefaultIfEmpty()
                select new MemberDetailsVM2 {
                    Mem_Id = m.mem_id, MemberName = m.membername, MemberNo = m.memberno, PerNo = m.perno, FatherName = m.fathername,
                    Address = ((m.preadd1 ?? "") + " " + (m.preadd2 ?? "") + " " + (m.preadd3 ?? "") + " " + (m.prepin ?? "")).Trim(),
                    DateOfBirth = m.dob, MobileNo = m.mobileno,
                    SocietyName = CSISContext.Gen_Bank_Name.Where(s => s.BrCode == brCode).Select(s => s.Bank_Name).FirstOrDefault(),
                    PhotoImage = m.memberphoto, NomineeName = m.nomineename, NomineeAge = m.nomineeage,
                    NomineeRelationShip = m.nomineerelationship, SBAccountNo = m.sbaccountno, BankName = b.Bank_Name ?? m.bankname,
                    IFSCCode = m.ifsccode, PANNo = m.panno, AadharNo = m.aadharno, SmartCardNo = m.smartcardno
                }).FirstOrDefaultAsync() ?? new();
        }

        public async Task<List<MemberLedgerVM>> GetMemberLedger(decimal MemId, int TrnType, DateTime FromDate, DateTime ToDate, string brCode)
        {
            var entries = from t in CSISContext.Mem_Trn
                          where t.Mem_Id == MemId && t.BrCode == brCode && !t.MemTrn_Delete && t.Voc_Status == "V"
                              && t.Trn_Type == TrnType && t.Trn_Date.Date <= ToDate
                          join l in CSISContext.Fin_Ledger.Where(l => l.BrCode == brCode) on t.Led_Id equals l.Led_Id into ledgers
                          from l in ledgers.DefaultIfEmpty()
                          select new { t, l.Led_Name };

            var rows = await (from e in entries where e.t.Trn_Date < FromDate
                group e.t by new { e.t.Led_Id, e.Led_Name } into g
                select new MemberLedgerVM { Led_Id = g.Key.Led_Id, Led_Name = g.Key.Led_Name, Voc_No = "OB", Trn_Date = FromDate,
                    Rpt_Amt = g.Sum(t => t.Rpt_Amt), Pmt_Amt = g.Sum(t => t.Pmt_Amt), IntCalc_Amt = g.Sum(t => t.IntCalc_Amt),
                    IntPaid_Amt = g.Sum(t => t.IntPaid_Amt) }).ToListAsync();
            rows.AddRange(await (from e in entries where e.t.Trn_Date >= FromDate
                join v in CSISContext.Fin_Voucher.Where(v => v.BrCode == brCode) on e.t.Voc_Id equals v.Voc_Id into vouchers
                from v in vouchers.DefaultIfEmpty()
                orderby e.t.Trn_Date, e.t.Trn_SlNo, e.t.Mem_Trn_Id
                select new MemberLedgerVM { Led_Id = e.t.Led_Id, Led_Name = e.Led_Name, Voc_No = v.Voc_No, Trn_Date = e.t.Trn_Date,
                    Rpt_Amt = e.t.Rpt_Amt, Pmt_Amt = e.t.Pmt_Amt, IntCalc_Amt = e.t.IntCalc_Amt, IntPaid_Amt = e.t.IntPaid_Amt,
                    SavingsAccountNo = TrnType == 7 ? CSISContext.SBCA_Master.Where(a => a.BrCode == brCode
                        && a.Mem_Id == MemId && a.Acc_Id == e.t.Acc_Id && !a.Acc_Delete).Select(a => a.Acc_No).FirstOrDefault() : null,
                    IntCalc_Date = e.t.IntCalc_Date, Voc_Id = v == null ? 0 : v.Voc_Id, Yr_Id = e.t.Yr_Id, Trn_SlNo = e.t.Trn_SlNo }).ToListAsync());

            var sign = TrnType is 1 or 5 ? -1 : 1;
            double balance = 0, interest = 0;
            foreach (var row in rows)
            {
                balance += sign * (row.Rpt_Amt.GetValueOrDefault() - row.Pmt_Amt.GetValueOrDefault());
                interest += row.IntCalc_Amt.GetValueOrDefault() - row.IntPaid_Amt.GetValueOrDefault();
                row.Bal_Amt = balance;
                row.IntBal_Amt = interest;
                row.Mem_Id = MemId;
                row.Trn_Type = TrnType;
                row.BrCode = brCode;
            }
            return rows;
        }

        public async Task<LoanLedgerVM> GetLoanLedger(decimal loanId, DateTime fromDate, DateTime toDate, string brCode)
        {
            var ledger = new LoanLedgerVM { Header = await GetLoanHeader(loanId, brCode) };
            if (ledger.Header.SchemeId == 0) return ledger;
            ledger.LoanROI = (await GetLoanLedgerROIAndPI(loanId, brCode)).Where(r => r.Roi_Wef.Date <= toDate).ToList();
            ledger.LoanInst = (await GetLoanLedgerInstalment(loanId, brCode)).Where(i => i.Inst_Wef.Date <= toDate).ToList();

            var opening = await GetLoanOBOnLoanId(loanId, fromDate, brCode);
            var rows = await GetLoanDetailsBetweenDatesOnLoanId(loanId, fromDate, toDate, brCode);
            if (opening.Loan_Id > 0) rows.Insert(0, opening);
            double principal = 0, overdue = 0, interest = 0, overdueInterest = 0, penal = 0;
            foreach (var row in rows)
            {
                principal += row.Disb_Amt - row.PrlColl_Amt;
                overdue += row.Prl_Dem - row.PrlColl_Amt;
                interest += row.IntCalc_Amt - row.IntColl_Amt;
                overdueInterest += row.IODCalc_Amt - row.IODColl_Amt;
                penal += row.PICalc_Amt - row.PIColl_Amt;
                row.Prl_OS = principal;
                row.Prl_OD = Math.Max(0, overdue);
                row.Int_Bal = interest;
                row.IOD_Bal = overdueInterest;
                row.PI_Bal = penal;
            }
            ledger.Transactions = rows;
            return ledger;
        }

        public async Task<LoanHeaderDetailsVM> GetLoanHeader(decimal LoanId, string brCode)
        {
            var result = await (from master in CSISContext.Loan_Master
                                join scheme in CSISContext.Loan_Schemes
                                   on master.Scheme_Id equals scheme.Scheme_Id
                                where master.Loan_Id == LoanId
                                   && !master.Loan_Delete && master.Voc_Status == "V"
                                   && master.BrCode == brCode
                                   && scheme.BrCode == brCode
                                select new LoanHeaderDetailsVM
                                {
                                    SchemeId = master.Scheme_Id,
                                    LoanNo = master.Loan_No,
                                    MemId = master.Mem_Id,
                                    PurposeId = master.Pur_Id,
                                    ApplicationNo = master.App_No, ResolutionNo = master.Res_No, ResolutionDate = master.Res_Date,
                                    RefinanceLoanNo = master.Reim_LNo, RefinanceVoucherNo = master.Reim_DvNo,
                                    MortgageSerialNo = master.Mort_SlNo,
                                    RegistrationOffice = CSISContext.Refer_Data.Where(r => r.BrCode == brCode && r.ReferId == master.Mort_Sro)
                                        .Select(r => r.ReferName).FirstOrDefault(),
                                    LoanAmount = master.San_Amt,
                                    DisbursementDate = master.San_Date,
                                    PrlPrd = master.Prl_Prd,
                                    IntPrd = master.Int_Prd,
                                    RateOfInterest = master.Roi,
                                    PenalRate = master.Pi,
                                    InstalmentAmount = master.Inst_Amt,
                                    FirstIntDueDate = master.FirstInt_DueDate,
                                    FirstPrlDueDate = master.FirstPrl_DueDate,
                                    SchemeName = scheme.Scheme_Name
                                }).FirstOrDefaultAsync();

            return result ?? new();
        }

        public async Task<List<Loan_Roi>> GetLoanLedgerROIAndPI(decimal loanid, string brCode)
        {
            return await CSISContext.Loan_Roi.AsNoTracking()
                .Where(r => r.Loan_Id == loanid && r.BrCode == brCode && !r.Loanroi_Delete && r.Voc_Status == "V")
                .OrderBy(r => r.Roi_Wef).ToListAsync();
        }

        public async Task<List<Loan_Inst>> GetLoanLedgerInstalment(decimal loanid, string brCode)
        {
            return await CSISContext.Loan_Inst.AsNoTracking()
                .Where(i => i.Loan_Id == loanid && i.BrCode == brCode && !i.Inst_Delete && i.Voc_Status == "V")
                .OrderBy(i => i.Inst_Wef).ToListAsync();
        }

        public async Task<LoanTransactionVM> GetLoanOBOnLoanId(decimal LoanId, DateTime FromDate, string brCode)
        {
            LoanTransactionVM ob = new LoanTransactionVM();
            var result = await CSISContext.Loan_Trn
                    .Where(trn => !trn.TrnTr_Delete && trn.Voc_Status == "V" &&
                                  trn.Loan_Id == LoanId &&
                                  trn.Trn_Date < FromDate &&
                                  trn.BrCode == brCode)
                    .GroupBy(trn => trn.Loan_Id)
                    .Select(g => new LoanTransactionVM
                    {
                        Loan_Id = g.Key,
                        Trn_Date = g.Max(trn => trn.Trn_Date),
                        Disb_Amt = g.Sum(trn => trn.Disb_Amt),
                        Due_Date = g.Max(trn => trn.Due_Date),
                        Disb_Date = g.Max(trn => trn.Disb_Date),
                        Prl_Sched = g.Sum(trn => trn.Prl_Sched),
                        Prl_Dem = g.Sum(trn => trn.Prl_Dem),
                        PICalc_Amt = g.Sum(trn => trn.PICalc_Amt),
                        PICalc_Date = g.Max(trn => trn.PICalc_Date),
                        IODCalc_Amt = g.Sum(trn => trn.IODCalc_Amt),
                        IODCalc_Date = g.Max(trn => trn.IODCalc_Date),
                        IntCalc_Amt = g.Sum(trn => trn.IntCalc_Amt),
                        IntCalc_Date = g.Max(trn => trn.IntCalc_Date),
                        PrlColl_Amt = g.Sum(trn => trn.PrlColl_Amt),
                        IntColl_Amt = g.Sum(trn => trn.IntColl_Amt),
                        IODColl_Amt = g.Sum(trn => trn.IODColl_Amt),
                        PIColl_Amt = g.Sum(trn => trn.PIColl_Amt)
                    })
                    .FirstOrDefaultAsync();
            if (result != null && result.Loan_Id > 0)
            {
                ob = result;
                ob.Trn_Status = "OB";
            }
            return ob;
        }

        public async Task<List<LoanTransactionVM>> GetLoanDetailsBetweenDatesOnLoanId(decimal LoanId, DateTime FromDate, DateTime ToDate, string brCode)
        {
            return await (from trn in CSISContext.Loan_Trn
                                  join voc in CSISContext.Fin_Voucher.Where(v => v.BrCode == brCode)
                                     on trn.Voc_Id equals voc.Voc_Id into vocJoin
                                  from voc in vocJoin.DefaultIfEmpty()
                                  where trn.Loan_Id == LoanId
                                     && !trn.TrnTr_Delete && trn.Voc_Status == "V"
                                     && trn.BrCode == brCode
                                     && trn.Trn_Date.Date >= FromDate.Date
                                     && trn.Trn_Date.Date <= ToDate.Date
                                  orderby trn.Trn_Date ascending, trn.Trn_SlNo, trn.Trn_Id
                                  select new LoanTransactionVM
                                  {
                                      Voc_Id = voc == null ? 0 : voc.Voc_Id,
                                      Loan_Id = trn.Loan_Id,
                                      Trn_Status = trn.Trn_Status,
                                      Trn_Date = trn.Trn_Date,
                                      Due_Date = trn.Due_Date,
                                      Disb_Date = trn.Disb_Date,
                                      Disb_Amt = trn.Disb_Amt,
                                      Prl_Sched = trn.Prl_Sched,
                                      Prl_Dem = trn.Prl_Dem,
                                      PICalc_Amt = trn.PICalc_Amt,
                                      PICalc_Date = trn.PICalc_Date,
                                      IODCalc_Amt = trn.IODCalc_Amt,
                                      IODCalc_Date = trn.IODCalc_Date,
                                      IntCalc_Amt = trn.IntCalc_Amt,
                                      IntCalc_Date = trn.IntCalc_Date,
                                      PrlColl_Amt = trn.PrlColl_Amt,
                                      IntColl_Amt = trn.IntColl_Amt,
                                      IODColl_Amt = trn.IODColl_Amt,
                                      PIColl_Amt = trn.PIColl_Amt,
                                      Voc_No = voc != null ? voc.Voc_No : null,
                                      Yr_Id = trn.Yr_Id ,
                                      BrCode = trn.BrCode
                                  }).ToListAsync();

        }

        public async Task<TDLedgerVM> GetTDLedgerVM(decimal TDId, DateTime FromDate, DateTime ToDate, string brCode)
        {
            TDLedgerVM ledger = new TDLedgerVM();
            var master = await CSISContext.TermDeposit_Master.AsNoTracking().FirstOrDefaultAsync(td =>
                td.TD_Id == TDId && td.BrCode == brCode && !td.TD_Delete && td.Voc_Status == "V");
            if (master == null) return ledger;
            var tdList = new List<TDLedgerTrn>();
            var entries = CSISContext.TermDeposit_Trn.Where(t => t.TD_Id == TDId && t.BrCode == brCode
                && !t.TD_Delete && t.Voc_Status == "V");
            var opening = await (from t in entries where t.Trn_Date < FromDate
                group t by t.TD_Id into g
                select new TDLedgerTrn {
                    TD_Id = g.Key, Trn_Date = FromDate, Voc_No = "OB",
                    DepositDemandAmount = g.Sum(t => t.DepositDemandAmount),
                    DepositReceiptAmount = g.Sum(t => t.DepositReceiptAmount), DepositPaidAmount = g.Sum(t => t.DepositPaidAmount),
                    InterestCalculatedAmount = g.Sum(t => t.InterestCalculatedAmount), InterestPaidAmount = g.Sum(t => t.InterestPaidAmount),
                    InterestAppliedDate = g.Max(t => t.InterestAppliedDate), PenalCalculatedAmount = g.Sum(t => t.PenalCalculatedAmount),
                    PenalAppliedDate = g.Max(t => t.PenalAppliedDate), PenalReceivedAmount = g.Sum(t => t.PenalReceivedAmount)
                }).FirstOrDefaultAsync();
            if (opening != null) tdList.Add(opening);
            tdList.AddRange(await (from t in entries where t.Trn_Date >= FromDate && t.Trn_Date.Date <= ToDate
                join v in CSISContext.Fin_Voucher.Where(v => v.BrCode == brCode) on t.Voc_Id equals v.Voc_Id into vouchers
                from v in vouchers.DefaultIfEmpty()
                orderby t.Trn_Date, t.Trn_SlNo, t.TDTrn_Id
                select new TDLedgerTrn {
                    TD_Id = t.TD_Id, Trn_Date = t.Trn_Date, Voc_No = v.Voc_No, Voc_Id = v == null ? 0 : v.Voc_Id,
                    DepositDemandAmount = t.DepositDemandAmount, DepositReceiptAmount = t.DepositReceiptAmount,
                    DepositPaidAmount = t.DepositPaidAmount, InterestCalculatedAmount = t.InterestCalculatedAmount,
                    InterestAppliedDate = t.InterestAppliedDate, InterestPaidAmount = t.InterestPaidAmount,
                    PenalCalculatedAmount = t.PenalCalculatedAmount, PenalAppliedDate = t.PenalAppliedDate,
                    PenalReceivedAmount = t.PenalReceivedAmount, Yr_Id = t.Yr_Id, BrCode = t.BrCode
                }).ToListAsync());

            ledger.TDMaster = master;
            ledger.TDScheme_Name = await CSISContext.TermDeposit_Schemes.Where(s => s.TDScheme_Id == master.TDScheme_Id
                && s.BrCode == brCode).Select(s => s.TDScheme_Name).FirstOrDefaultAsync();
            ledger.TDTrnList = tdList;
            double deposit = 0, interest = 0, penal = 0;
            foreach (var row in tdList)
            {
                deposit += row.DepositReceiptAmount - row.DepositPaidAmount;
                interest += row.InterestCalculatedAmount - row.InterestPaidAmount;
                penal += row.PenalCalculatedAmount - row.PenalReceivedAmount;
                row.DepositBalance = deposit;
                row.InterestPayableAmount = interest;
                row.PenalReceivableAmount = penal;
            }
            return ledger;
        }
    }
}
