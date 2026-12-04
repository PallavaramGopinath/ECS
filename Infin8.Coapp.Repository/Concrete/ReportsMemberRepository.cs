using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Npgsql;
using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class ReportsMemberRepository : Repository<Reports_Master>, IReportsMemberRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public ReportsMemberRepository(CSISContext context) : base(context)
        {
        }

        public async Task<List<rptMemberTrn>> GetRptMemberTrn(DateTime fromDate, DateTime toDate, int trnType, string brCode)
        {
            //List<rptMemberTrn> memTrnList = new List<rptMemberTrn>();
            var memTrnList = new List<rptMemberTrn>();
            try
            {
                #region linq
                // LINQ conversion of the SQL query - revised approach to avoid Union issues

                if (trnType == 2 || trnType == 3 || trnType == 6) // type 2=dueby, type 3=share capital, type 6=staff due by
                {
                    // Create a query to get all required data
                    var query = await (from mt in CSISContext.Mem_Trn
                                       join mm in CSISContext.mem_master on mt.Mem_Id equals mm.mem_id
                                       join fl in CSISContext.Fin_Ledger on mt.Led_Id equals fl.Led_Id
                                       where mt.Trn_Type == trnType
                                       && mt.BrCode == brCode
                                       && fl.BrCode == brCode
                                       && mm.brcode == brCode
                                       && mt.MemTrn_Delete == false
                                       select new { mt, mm, fl }).ToListAsync();

                    // Get opening balances
                    var openingBalances = query
                        .Where(x => x.mt.Trn_Date < fromDate && x.mt.IntCalc_Amt == 0 && x.mt.IntPaid_Amt == 0)
                        .GroupBy(x => new { x.mt.Mem_Id, x.mt.Led_Id, x.mt.Trn_Type, x.mm.memberno, x.mm.perno, x.mm.membername, x.fl.Led_Name })
                        .Select(g => new rptMemberTrn
                        {
                            Mem_Id = g.Key.Mem_Id,
                            Led_Id = g.Key.Led_Id,
                            Trn_Type = (byte)g.Key.Trn_Type,
                            Trn_Date = g.Max(x => x.mt.Trn_Date),
                            MemberNo = g.Key.memberno,
                            PerNo = g.Key.perno,
                            MemberName = g.Key.membername,
                            Led_Name = g.Key.Led_Name,
                            Amt_OB = (double)(g.Sum(x => x.mt.Rpt_Amt) - g.Sum(x => x.mt.Pmt_Amt)),
                            Rpt_Amt = 0,
                            Pmt_Amt = 0,
                            Trn_SlNo = 0
                        })
                        .Where(x => x.Amt_OB > 0)
                        .ToList();

                    // Get transactions within date range
                    var transactions = query
                        .Where(x => x.mt.Trn_Date >= fromDate && x.mt.Trn_Date <= toDate && (x.mt.Rpt_Amt > 0 || x.mt.Pmt_Amt > 0))
                        .Select(x => new rptMemberTrn
                        {
                            Mem_Id = x.mt.Mem_Id,
                            Led_Id = x.mt.Led_Id,
                            Trn_Type = x.mt.Trn_Type,
                            Trn_Date = x.mt.Trn_Date,
                            MemberNo = x.mm.memberno,
                            PerNo = x.mm.perno,
                            MemberName = x.mm.membername,
                            Led_Name = x.fl.Led_Name,
                            Amt_OB = 0,
                            Rpt_Amt = x.mt.Rpt_Amt,
                            Pmt_Amt = x.mt.Pmt_Amt,
                            Trn_SlNo = x.mt.Trn_SlNo
                        })
                        .ToList();

                    // Combine results (avoid using Union)
                    memTrnList = openingBalances.Concat(transactions)
                        .OrderBy(r => r.Led_Id)
                        .ThenBy(r => r.Mem_Id)
                        .ThenBy(r => r.Trn_Date)
                        .ThenBy(r => r.Trn_SlNo)
                        .ToList();
                }
                else if (trnType == 1 || trnType == 5) // type 1=due to, type 5=staff due to
                {
                    // Create a query to get all required data
                    var query = await (from mt in CSISContext.Mem_Trn
                                       join mm in CSISContext.mem_master on mt.Mem_Id equals mm.mem_id
                                       join fl in CSISContext.Fin_Ledger on mt.Led_Id equals fl.Led_Id
                                       where mt.Trn_Type == trnType && mt.MemTrn_Delete == false
                                       && mt.BrCode == brCode && mt.Voc_Status == "V"
                                       && mm.brcode == brCode
                                       && fl.BrCode == brCode
                                       select new { mt, mm, fl }).ToListAsync();

                    // Get opening balances with different formula
                    var openingBalances = query
                        .Where(x => x.mt.Trn_Date < fromDate)
                        .GroupBy(x => new { x.mt.Mem_Id, x.mt.Led_Id, x.mt.Trn_Type, x.mm.memberno, x.mm.perno, x.mm.membername, x.fl.Led_Name })
                        .Select(g => new rptMemberTrn
                        {
                            Mem_Id = g.Key.Mem_Id,
                            Led_Id = g.Key.Led_Id,
                            Trn_Type = (byte)g.Key.Trn_Type,
                            Trn_Date = g.Max(x => x.mt.Trn_Date),
                            MemberNo = g.Key.memberno,
                            PerNo = g.Key.perno,
                            MemberName = g.Key.membername,
                            Led_Name = g.Key.Led_Name,
                            Amt_OB = (double)(g.Sum(x => x.mt.Pmt_Amt) - g.Sum(x => x.mt.Rpt_Amt)),
                            Rpt_Amt = 0,
                            Pmt_Amt = 0,
                            Trn_SlNo = 0
                        })
                        .Where(x => x.Amt_OB > 0)
                        .ToList();

                    // Get transactions within date range
                    var transactions = query
                        .Where(x => x.mt.Trn_Date >= fromDate && x.mt.Trn_Date <= toDate && (x.mt.Rpt_Amt > 0 || x.mt.Pmt_Amt > 0))
                        .Select(x => new rptMemberTrn
                        {
                            Mem_Id = x.mt.Mem_Id,
                            Led_Id = x.mt.Led_Id,
                            Trn_Type = x.mt.Trn_Type,
                            Trn_Date = x.mt.Trn_Date,
                            MemberNo = x.mm.memberno,
                            PerNo = x.mm.perno,
                            MemberName = x.mm.membername,
                            Led_Name = x.fl.Led_Name,
                            Amt_OB = 0,
                            Rpt_Amt = x.mt.Rpt_Amt,
                            Pmt_Amt = x.mt.Pmt_Amt,
                            Trn_SlNo = x.mt.Trn_SlNo
                        })
                        .ToList();

                    // Combine results (avoid using Union)
                    memTrnList = openingBalances.Concat(transactions)
                        .OrderBy(r => r.Led_Id)
                        .ThenBy(r => r.Mem_Id)
                        .ThenBy(r => r.Trn_Date)
                        .ThenBy(r => r.Trn_SlNo)
                        .ToList();
                }

                #endregion 

                var memTrnTmp = memTrnList.OrderBy(x => x.Led_Id).ThenBy(x => x.Mem_Id).ThenBy(x => x.Trn_Date).ThenBy(x => x.Trn_SlNo).ToList();

                #region commented, this code moved to handler
                //double OB = 0, CB = 0;
                //decimal memId = 0, ledId = 0;
                //foreach (var trn in memTrnTmp)
                //{
                //    if (memId == trn.Mem_Id && ledId != trn.Led_Id)
                //    {
                //        ledId = trn.Led_Id;
                //        OB = trn.Amt_OB;
                //        CB = trn.Amt_OB;
                //    }

                //    if (memId != trn.Mem_Id && ledId != trn.Led_Id)
                //    {
                //        memId = trn.Mem_Id;
                //        ledId = trn.Led_Id;
                //        OB = trn.Amt_OB;
                //        CB = trn.Amt_OB;
                //    }

                //    if (memId != trn.Mem_Id && ledId == trn.Led_Id)
                //    {
                //        memId = trn.Mem_Id;
                //        OB = trn.Amt_OB;
                //        CB = trn.Amt_OB;
                //    }
                //    switch (trn.Trn_Type)
                //    {
                //        case 1:
                //        case 5:
                //            CB += Convert.ToDouble(trn.Pmt_Amt) - Convert.ToDouble(trn.Rpt_Amt);
                //            break;
                //        case 2:
                //        case 3:
                //        case 6:
                //            CB += Convert.ToDouble(trn.Rpt_Amt) - Convert.ToDouble(trn.Pmt_Amt);
                //            break;
                //    }
                //    trn.Amt_CB = CB;
                //}
                #endregion 

                if (memTrnTmp != null)
                {
                    memTrnList = memTrnTmp.ToList();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Error in fetching Member's transaction data " + ex.Message);
                memTrnList = new();
            }
            return memTrnList;
        }

        public async Task<List<rptMemberTrn>> GetRptMemberTrnOS(DateTime toDate, int trnType, string brCode)
        {
            var memTrnList = new List<rptMemberTrn>();
            try
            {
                #region linq
                if (trnType == 2 || trnType == 3 || trnType == 6)
                {
                    var query = from memTrn in CSISContext.Mem_Trn
                                join finLedger in CSISContext.Fin_Ledger on memTrn.Led_Id equals finLedger.Led_Id
                                join memMaster in CSISContext.mem_master on memTrn.Mem_Id equals memMaster.mem_id
                                where memTrn.BrCode == brCode && memMaster.brcode == brCode && finLedger.BrCode == brCode
                                      && memTrn.Voc_Status == "V" && memTrn.Trn_Type == trnType
                                      && memTrn.Trn_Date <= toDate
                                      && memTrn.MemTrn_Delete == false
                                      && memMaster.membertype <= 4
                                select new { memTrn, finLedger, memMaster } into joined
                                group joined by new
                                {
                                    joined.memTrn.Trn_Type,
                                    joined.memTrn.Mem_Id,
                                    joined.memTrn.Led_Id,
                                    joined.finLedger.Led_Name,
                                    joined.memMaster.memberno,
                                    joined.memMaster.perno,
                                    joined.memMaster.membername
                                } into g
                                select new
                                {
                                    g.Key,
                                    AmtCB = g.Sum(x => x.memTrn.Rpt_Amt) - g.Sum(x => x.memTrn.Pmt_Amt)
                                } into result
                                where result.AmtCB > 0
                                orderby result.Key.Led_Name, result.Key.memberno
                                select new rptMemberTrn
                                {
                                    Trn_Type = result.Key.Trn_Type,
                                    Mem_Id = result.Key.Mem_Id,
                                    Led_Id = result.Key.Led_Id,
                                    Amt_CB  = (double)result.AmtCB,
                                    Led_Name = result.Key.Led_Name,
                                    MemberNo = result.Key.memberno,
                                    PerNo = result.Key.perno,
                                    MemberName = result.Key.membername
                                };
                    if (query != null && query.Any())
                    {
                        memTrnList = await query.ToListAsync();
                    }
                }

                else if (trnType == 1 || trnType == 5) // type 1=due to, type 5=staff due to
                {
                    var query = from memTrn in CSISContext.Mem_Trn
                                join finLedger in CSISContext.Fin_Ledger on memTrn.Led_Id equals finLedger.Led_Id
                                join memMaster in CSISContext.mem_master on memTrn.Mem_Id equals memMaster.mem_id
                                where memTrn.BrCode == brCode && memMaster.brcode == brCode && finLedger.BrCode == brCode
                                      && memTrn.Voc_Status == "V" && memTrn.Trn_Type == trnType
                                      && memTrn.Trn_Date <= toDate
                                      && memTrn.MemTrn_Delete == false
                                      && memMaster.membertype <= 4
                                select new { memTrn, finLedger, memMaster } into joined
                                group joined by new
                                {
                                    joined.memTrn.Trn_Type,
                                    joined.memTrn.Mem_Id,
                                    joined.memTrn.Led_Id,
                                    joined.finLedger.Led_Name,
                                    joined.memMaster.memberno,
                                    joined.memMaster.perno,
                                    joined.memMaster.membername
                                } into g
                                select new
                                {
                                    g.Key,
                                    AmtCB = g.Sum(x => x.memTrn.Pmt_Amt) - g.Sum(x => x.memTrn.Rpt_Amt)
                                } into result
                                where result.AmtCB > 0
                                orderby result.Key.Led_Name, result.Key.memberno
                                select new rptMemberTrn
                                {
                                    Trn_Type = result.Key.Trn_Type,
                                    Mem_Id = result.Key.Mem_Id,
                                    Led_Id = result.Key.Led_Id,
                                    Amt_CB = (double)result.AmtCB,
                                    Led_Name = result.Key.Led_Name,
                                    MemberNo = result.Key.memberno,
                                    PerNo = result.Key.perno,
                                    MemberName = result.Key.membername
                                };
                    if (query != null && query.Any())
                    {
                        memTrnList = await query.ToListAsync();
                    }
                }
                #endregion 
            }
            catch (Exception ex)
            {
                Console.WriteLine("Error in fetching Member's transaction data " + ex.Message);
                memTrnList = new();
            }
            return memTrnList;
        }

        public async Task<List<rptMemberTrn>> GetRptMemberTrnNew(DateTime fromDate, DateTime toDate, int trnType, string brCode)
        {
            var memTrnList = new List<rptMemberTrn>();
            try
            {
                #region old linq
                //if (trnType == 2 || trnType == 3 || trnType == 6)    // type 2= dueby, type 3= share capital, type 6= staff due by
                //{
                //    memTrnList = await (from mt in CSISContext.Mem_Trn
                //                        join fl in CSISContext.Fin_Ledger on mt.Led_Id equals fl.Led_Id
                //                        join mm in CSISContext.mem_master on mt.Mem_Id equals mm.mem_id
                //                        where mt.Trn_Type == trnType &&
                //                              mt.Trn_Date <= toDate &&
                //                              mt.MemTrn_Delete == false &&
                //                              mm.membertype <= 4 &&
                //                              mt.BrCode == brCode &&
                //                              fl.BrCode == brCode &&
                //                              mm.brcode == brCode
                //                        group new { mt, fl, mm } by new
                //                        {
                //                            mt.Trn_Type,
                //                            mt.Mem_Id,
                //                            mt.Led_Id,
                //                            fl.Led_Name,
                //                            mm.memberno,
                //                            mm.perno,
                //                            mm.membername,
                //                            mt.Trn_Date 
                //                        } into g
                //                        // let balance = g.Sum(x => x.mt.Rpt_Amt) - g.Sum(x => x.mt.Pmt_Amt)
                //                        where g.Sum(x => x.mt.Rpt_Amt) - g.Sum(x => x.mt.Pmt_Amt) > 0
                //                        orderby g.Key.Led_Name, g.Key.memberno
                //                        select new rptMemberTrn
                //                        {
                //                            Trn_Type = g.Key.Trn_Type,
                //                            Trn_Date = g.Key.Trn_Date,
                //                            Mem_Id = g.Key.Mem_Id,
                //                            Led_Id = g.Key.Led_Id,
                //                            Amt_CB = g.Sum(x => x.mt.Rpt_Amt) - g.Sum(x => x.mt.Pmt_Amt), ///(double)balance,
                //                            Led_Name = g.Key.Led_Name,
                //                            MemberNo = g.Key.memberno,
                //                            PerNo = g.Key.perno,
                //                            MemberName = g.Key.membername
                //                        }).ToListAsync();
                //}
                //else if (trnType == 1 || trnType == 5)   // type 1= due to, type 5= staff due to
                //{
                //    memTrnList = await (from mt in CSISContext.Mem_Trn
                //                        join fl in CSISContext.Fin_Ledger on mt.Led_Id equals fl.Led_Id
                //                        join mm in CSISContext.mem_master on mt.Mem_Id equals mm.mem_id
                //                        where mt.Trn_Type == trnType &&
                //                              mt.Trn_Date <= toDate &&
                //                              mt.MemTrn_Delete == false &&
                //                              mm.membertype <= 4 &&
                //                              mt.BrCode == brCode &&
                //                              fl.BrCode == brCode &&
                //                              mm.brcode == brCode
                //                        group new { mt, fl, mm } by new
                //                        {
                //                            mt.Trn_Type,
                //                            mt.Mem_Id,
                //                            mt.Led_Id,
                //                            fl.Led_Name,
                //                            mm.memberno,
                //                            mm.perno,
                //                            mm.membername,
                //                            mt.Trn_Date 
                //                        } into g
                //                        //let balance = g.Sum(x => x.mt.Pmt_Amt) - g.Sum(x => x.mt.Rpt_Amt)
                //                        where g.Sum(x => x.mt.Pmt_Amt) - g.Sum(x => x.mt.Rpt_Amt) > 0
                //                        orderby g.Key.Led_Name, g.Key.memberno
                //                        select new rptMemberTrn
                //                        {
                //                            Trn_Type = g.Key.Trn_Type,
                //                            Trn_Date = g.Key.Trn_Date,
                //                            Mem_Id = g.Key.Mem_Id,
                //                            Led_Id = g.Key.Led_Id,
                //                            Amt_CB = g.Sum(x => x.mt.Pmt_Amt) - g.Sum(x => x.mt.Rpt_Amt), ///(double)balance,
                //                            Led_Name = g.Key.Led_Name,
                //                            MemberNo = g.Key.memberno,
                //                            PerNo = g.Key.perno,
                //                            MemberName = g.Key.membername
                //                        }).ToListAsync();
                //}
                #endregion

                #region linq new
                // First part - Opening Balance query
                var openingBalanceQuery = GetOpeningBalanceQuery(fromDate, trnType, brCode);

                // Second part - Transaction period query
                var transactionPeriodQuery = GetTransactionPeriodQuery(fromDate, toDate, trnType, brCode);

                // Union the two queries
                var unionQuery = openingBalanceQuery.Union(transactionPeriodQuery);

                // Execute the query
                var rawResults = await unionQuery.ToListAsync();

                // Group and aggregate the results
                memTrnList = (from mem in rawResults
                              group mem by new
                              {
                                  mem.Mem_Id,
                                  mem.MemberNo,
                                  mem.PerNo,
                                  mem.MemberName,
                                  mem.Trn_Type,
                                  mem.Trn_Date,
                                  mem.Led_Id,
                                  mem.Led_Name
                              } into g
                              select new rptMemberTrn
                              {
                                  Mem_Id = g.Key.Mem_Id,
                                  MemberNo = g.Key.MemberNo,
                                  PerNo = g.Key.PerNo,
                                  MemberName = g.Key.MemberName,
                                  Trn_Type = g.Key.Trn_Type,
                                  Trn_Date = g.Key.Trn_Date,
                                  Led_Id = g.Key.Led_Id,
                                  Led_Name = g.Key.Led_Name,
                                  Amt_OB = g.Sum(trn => trn.Amt_OB),
                                  Rpt_Amt = g.Sum(trn => trn.Rpt_Amt),
                                  Pmt_Amt = g.Sum(trn => trn.Pmt_Amt)
                              })
                              .OrderBy(x => x.Trn_Type)
                              .ThenBy(x => x.Mem_Id)
                              .ThenBy(x => x.Led_Id)
                              .ThenBy(x => x.Trn_Date)
                              .ToList();

                // Calculate closing balance for each transaction
                decimal memId = 0, ledId = 0;
                double OB = 0, CB = 0;
                foreach (var trn in memTrnList)
                {
                    if (memId == trn.Mem_Id && ledId != trn.Led_Id)
                    {
                        ledId = trn.Led_Id;
                        OB = trn.Amt_OB;
                        CB = trn.Amt_OB;
                    }
                    if (memId != trn.Mem_Id && ledId != trn.Led_Id)
                    {
                        memId = trn.Mem_Id;
                        ledId = trn.Led_Id;
                        OB = trn.Amt_OB;
                        CB = trn.Amt_OB;
                    }
                    if (memId != trn.Mem_Id && ledId == trn.Led_Id)
                    {
                        memId = trn.Mem_Id;
                        OB = trn.Amt_OB;
                        CB = trn.Amt_OB;
                    }
                    switch (trn.Trn_Type)
                    {
                        case 1: /// member due to
                        case 5: /// staff due to
                                /// trn.Amt_CB = trn.Amt_OB + Convert.ToDouble(trn.Pmt_Amt) - Convert.ToDouble(trn.Rpt_Amt);
                            CB += Convert.ToDouble(trn.Pmt_Amt) - Convert.ToDouble(trn.Rpt_Amt);
                            break;
                        case 2: /// member due by
                        case 3: /// share capital
                        case 6: /// staff due by
                                /// trn.Amt_CB = trn.Amt_OB + Convert.ToDouble(trn.Rpt_Amt) - Convert.ToDouble(trn.Pmt_Amt);\
                            CB += Convert.ToDouble(trn.Rpt_Amt) - Convert.ToDouble(trn.Pmt_Amt);
                            break;
                    }
                    trn.Amt_CB = CB;
                }
                #endregion

            }
            catch (Exception ex)
            {
                Console.WriteLine("Error in fecthing member shedule " + ex.Message);
            }
            return memTrnList;
        }

        private IQueryable<rptMemberTrn> GetOpeningBalanceQuery(DateTime fromDate, int trnType, string brCode)
        {
            switch (trnType)
            {
                case 1: /// member due to
                case 5: /// staff due to
                    return (from mt in CSISContext.Mem_Trn
                            join mm in CSISContext.mem_master on mt.Mem_Id equals mm.mem_id
                            join fl in CSISContext.Fin_Ledger on mt.Led_Id equals fl.Led_Id
                            where mt.BrCode == brCode && mm.brcode == brCode && fl.BrCode == brCode && mt.Voc_Status == "V" && !mt.MemTrn_Delete &&
                                  mt.Trn_Date < fromDate &&
                                  mt.Trn_Type == trnType
                            group new { mt, mm, fl } by new
                            {
                                mt.Mem_Id,
                                mm.memberno,
                                mm.perno,
                                mm.membername,
                                mt.Trn_Type,
                                mt.Led_Id,
                                fl.Led_Name
                            } into g
                            where g.Sum(x => x.mt.Pmt_Amt) - g.Sum(x => x.mt.Rpt_Amt) > 0
                            select new rptMemberTrn
                            {
                                Mem_Id = g.Key.Mem_Id,
                                MemberNo = g.Key.memberno,
                                PerNo = g.Key.perno,
                                MemberName = g.Key.membername,
                                Trn_Type = g.Key.Trn_Type,
                                Trn_Date = g.Max(x => x.mt.Trn_Date),
                                Led_Id = g.Key.Led_Id,
                                Led_Name = g.Key.Led_Name,
                                Amt_OB = (double)(g.Sum(x => x.mt.Pmt_Amt) - g.Sum(x => x.mt.Rpt_Amt)),
                                Rpt_Amt = 0,
                                Pmt_Amt = 0
                            });

                case 2: /// member due by
                case 3: /// share capital
                case 6: /// staff due by
                    return (from mt in CSISContext.Mem_Trn
                            join mm in CSISContext.mem_master on mt.Mem_Id equals mm.mem_id
                            join fl in CSISContext.Fin_Ledger on mt.Led_Id equals fl.Led_Id
                            where mt.BrCode == brCode && mm.brcode == brCode && fl.BrCode == brCode && mt.Voc_Status == "V" && !mt.MemTrn_Delete &&
                                  mt.Trn_Date < fromDate &&
                                  mt.Trn_Type == trnType
                            group new { mt, mm, fl } by new
                            {
                                mt.Mem_Id,
                                mm.memberno,
                                mm.perno,
                                mm.membername,
                                mt.Trn_Type,
                                mt.Led_Id,
                                fl.Led_Name
                            } into g
                            where g.Sum(x => x.mt.Rpt_Amt) - g.Sum(x => x.mt.Pmt_Amt) > 0
                            select new rptMemberTrn
                            {
                                Mem_Id = g.Key.Mem_Id,
                                MemberNo = g.Key.memberno,
                                PerNo = g.Key.perno,
                                MemberName = g.Key.membername,
                                Trn_Type = g.Key.Trn_Type,
                                Trn_Date = g.Max(x => x.mt.Trn_Date),
                                Led_Id = g.Key.Led_Id,
                                Led_Name = g.Key.Led_Name,
                                Amt_OB = (double)(g.Sum(x => x.mt.Rpt_Amt) - g.Sum(x => x.mt.Pmt_Amt)),
                                Rpt_Amt = 0,
                                Pmt_Amt = 0
                            });

                default:
                    return CSISContext.Mem_Trn.Where(x => false).Select(x => new rptMemberTrn()); // Empty query
            }
        }

        private IQueryable<rptMemberTrn> GetTransactionPeriodQuery(DateTime fromDate, DateTime toDate, int trnType, string brCode)
        {
            return (from mt in CSISContext.Mem_Trn
                    join mm in CSISContext.mem_master on mt.Mem_Id equals mm.mem_id
                    join fl in CSISContext.Fin_Ledger on mt.Led_Id equals fl.Led_Id
                    where mt.BrCode == brCode && mm.brcode == brCode && fl.BrCode == brCode && mt.Voc_Status == "V" && !mt.MemTrn_Delete &&
                          mt.Trn_Date >= fromDate &&
                          mt.Trn_Date <= toDate &&
                          mt.Trn_Type == trnType
                    group new { mt, mm, fl } by new
                    {
                        mt.Mem_Id,
                        mm.memberno,
                        mm.perno,
                        mm.membername,
                        mt.Trn_Type,
                        mt.Led_Id,
                        fl.Led_Name,
                        mt.Trn_Date
                    } into g
                    where g.Sum(x => x.mt.Rpt_Amt) > 0 || g.Sum(x => x.mt.Pmt_Amt) > 0
                    select new rptMemberTrn
                    {
                        Mem_Id = g.Key.Mem_Id,
                        MemberNo = g.Key.memberno,
                        PerNo = g.Key.perno,
                        MemberName = g.Key.membername,
                        Trn_Type = g.Key.Trn_Type,
                        Trn_Date = g.Key.Trn_Date,
                        Led_Id = g.Key.Led_Id,
                        Led_Name = g.Key.Led_Name,
                        Amt_OB = 0,
                        Rpt_Amt = (double)g.Sum(x => x.mt.Rpt_Amt),
                        Pmt_Amt = (double)g.Sum(x => x.mt.Pmt_Amt)
                    });
        }

        // ---------------------------------------------------------------------------------------------
        // Personal register (report 84), ported from TSIS GetPersonalRegister. BrCode on every alias.
        // ---------------------------------------------------------------------------------------------

        public async Task<List<PersonalRegisterMember>> GetRegisterMembersAsync(string fromMemNo, string toMemNo, string brCode)
        {
            return await (from mm in CSISContext.mem_master
                          join office in CSISContext.Refer_Data.Where(r => r.BrCode == brCode) on mm.office_id equals office.ReferId into officeJoin
                          from office in officeJoin.DefaultIfEmpty()
                          where mm.brcode == brCode && !mm.memberdelete
                                && mm.memberno!.CompareTo(fromMemNo) >= 0 && mm.memberno!.CompareTo(toMemNo) <= 0
                          orderby mm.memberno
                          select new PersonalRegisterMember
                          {
                              Mem_Id = mm.mem_id, MemberNo = mm.memberno, PerNo = mm.perno, MemberName = mm.membername,
                              TokenNo = mm.tickettokengangno, OfficeName = office.ReferName, SuretyMem_Id = mm.suretymem_id
                          }).AsNoTracking().ToListAsync();
        }

        public async Task<List<PersonalRegisterMember>> GetRegisterMembersByIdAsync(IEnumerable<decimal> memIds, string brCode)
        {
            var ids = memIds.Distinct().ToList();
            return await (from mm in CSISContext.mem_master
                          where ids.Contains(mm.mem_id) && mm.brcode == brCode && !mm.memberdelete
                          select new PersonalRegisterMember
                          {
                              Mem_Id = mm.mem_id, MemberNo = mm.memberno, PerNo = mm.perno, MemberName = mm.membername,
                              TokenNo = mm.tickettokengangno, SuretyMem_Id = mm.suretymem_id
                          }).AsNoTracking().ToListAsync();
        }

        public async Task<List<PersonalRegisterMovement>> GetRegisterMovementsAsync(IEnumerable<decimal> memIds, DateTime toDate, string brCode)
        {
            var ids = memIds.Distinct().ToList();
            DateTime periodEnd = toDate.Date.AddDays(1);
            var vouchers = CSISContext.Fin_Voucher.Where(v => v.BrCode == brCode);

            // share capital (3), due by (2), due to (1)
            var memTrn = await (from mt in CSISContext.Mem_Trn
                                join fl in CSISContext.Fin_Ledger on mt.Led_Id equals fl.Led_Id
                                join fv in vouchers on mt.Voc_Id equals fv.Voc_Id into fvJoin
                                from fv in fvJoin.DefaultIfEmpty()
                                where ids.Contains(mt.Mem_Id) && !mt.MemTrn_Delete && mt.Voc_Status == "V" && mt.Trn_Date < periodEnd
                                      && (mt.Trn_Type == 1 || mt.Trn_Type == 2 || mt.Trn_Type == 3)
                                      && mt.BrCode == brCode && fl.BrCode == brCode
                                select new PersonalRegisterMovement
                                {
                                    Module = mt.Trn_Type == 3 ? "SC" : mt.Trn_Type == 2 ? "DUEBY" : "DUETO",
                                    Mem_Id = mt.Mem_Id, AccountKey = mt.Led_Id, Acc_Name = fl.Led_Name,
                                    Trn_Date = mt.Trn_Date, Trn_SlNo = mt.Trn_SlNo,
                                    Voc_No = fv.Voc_No, Voc_Rpt_No = fv.Voc_Rpt_No, Voc_Type = fv == null ? 0 : fv.Voc_Type,
                                    Rpt = mt.Rpt_Amt, Pmt = mt.Pmt_Amt, IntCalc = mt.IntCalc_Amt, IntPaid = mt.IntPaid_Amt
                                }).AsNoTracking().ToListAsync();

            var loans = await (from t in CSISContext.Loan_Trn
                               join lm in CSISContext.Loan_Master on t.Loan_Id equals lm.Loan_Id
                               join ls in CSISContext.Loan_Schemes on lm.Scheme_Id equals ls.Scheme_Id
                               join fv in vouchers on t.Voc_Id equals fv.Voc_Id into fvJoin
                               from fv in fvJoin.DefaultIfEmpty()
                               where ids.Contains(lm.Mem_Id) && !lm.Loan_Delete && !t.TrnTr_Delete && t.Voc_Status == "V" && t.Trn_Date < periodEnd
                                     && t.BrCode == brCode && lm.BrCode == brCode && ls.BrCode == brCode
                               select new PersonalRegisterMovement
                               {
                                   Module = "LOAN", Mem_Id = lm.Mem_Id, AccountKey = lm.Loan_Id, Acc_No = lm.Loan_No, Acc_Name = ls.Scheme_Name,
                                   Trn_Date = t.Trn_Date, Trn_SlNo = t.Trn_SlNo,
                                   Voc_No = fv.Voc_No, Voc_Rpt_No = fv.Voc_Rpt_No, Voc_Type = fv == null ? 0 : fv.Voc_Type,
                                   Rpt = t.PrlColl_Amt, Pmt = t.Disb_Amt, IntCalc = t.IntCalc_Amt, IntPaid = t.IntColl_Amt,
                                   PICalc = t.PICalc_Amt, PIPaid = t.PIColl_Amt
                               }).AsNoTracking().ToListAsync();

            var deposits = await (from dt in CSISContext.Deposit_Trn
                                  join dm in CSISContext.Deposit_Masters on dt.Deposit_Id equals dm.Deposit_Id
                                  join fv in vouchers on dt.Voc_Id equals fv.Voc_Id into fvJoin
                                  from fv in fvJoin.DefaultIfEmpty()
                                  where ids.Contains(dt.Mem_Id) && dt.Is_Active && dt.Trn_Date < periodEnd
                                        && dt.BrCode == brCode && dm.BrCode == brCode
                                  select new PersonalRegisterMovement
                                  {
                                      Module = "DEP", Mem_Id = dt.Mem_Id, AccountKey = dt.Deposit_Id, Acc_Name = dm.Deposit_Name,
                                      Trn_Date = dt.Trn_Date, Trn_SlNo = dt.Trn_SlNo,
                                      Voc_No = fv.Voc_No, Voc_Rpt_No = fv.Voc_Rpt_No, Voc_Type = fv == null ? 0 : fv.Voc_Type,
                                      Rpt = dt.Receipt_Amount, Pmt = dt.Paid_Amount,
                                      IntCalc = dt.Interest_Calculated_Amount, IntPaid = dt.Interest_Paid_Amount,
                                      PICalc = dt.Penal_Interest_Calculated_Amount, PIPaid = dt.Penal_Interest_Received_Amount
                                  }).AsNoTracking().ToListAsync();

            // recurring (R) and fixed (F) deposits; TSIS printed only RDs
            var rds = await (from tt in CSISContext.TermDeposit_Trn
                             join tm in CSISContext.TermDeposit_Master on tt.TD_Id equals tm.TD_Id
                             join ts in CSISContext.TermDeposit_Schemes on tm.TDScheme_Id equals ts.TDScheme_Id
                             join fv in vouchers on tt.Voc_Id equals fv.Voc_Id into fvJoin
                             from fv in fvJoin.DefaultIfEmpty()
                             where ids.Contains(tm.Mem_Id) && (ts.TDSchemeType == "R" || ts.TDSchemeType == "F") && !tm.TD_Delete && !tt.TD_Delete && tt.Voc_Status == "V"
                                   && tt.Trn_Date < periodEnd
                                   && tt.BrCode == brCode && tm.BrCode == brCode && ts.BrCode == brCode
                             select new PersonalRegisterMovement
                             {
                                 Module = ts.TDSchemeType == "F" ? "FD" : "RD", Mem_Id = tm.Mem_Id, AccountKey = tm.TD_Id, Acc_No = tm.TD_No, Acc_Name = ts.TDScheme_Name,
                                 Trn_Date = tt.Trn_Date, Trn_SlNo = tt.Trn_SlNo,
                                 Voc_No = fv.Voc_No, Voc_Rpt_No = fv.Voc_Rpt_No, Voc_Type = fv == null ? 0 : fv.Voc_Type,
                                 Rpt = tt.DepositReceiptAmount, Pmt = tt.DepositPaidAmount,
                                 IntCalc = tt.InterestCalculatedAmount, IntPaid = tt.InterestPaidAmount,
                                 PICalc = tt.PenalCalculatedAmount, PIPaid = tt.PenalReceivedAmount
                             }).AsNoTracking().ToListAsync();

            return memTrn.Concat(loans).Concat(deposits).Concat(rds).ToList();
        }

        public async Task<Dictionary<decimal, double>> GetShareCapitalBalancesAsync(IEnumerable<decimal> memIds, decimal shareCapitalLedId, DateTime asOnDate, string brCode)
        {
            var ids = memIds.Distinct().ToList();
            DateTime periodEnd = asOnDate.Date.AddDays(1);
            var rows = await (from mt in CSISContext.Mem_Trn
                              where ids.Contains(mt.Mem_Id) && mt.Trn_Type == 3 && mt.Led_Id == shareCapitalLedId
                                    && !mt.MemTrn_Delete && mt.Voc_Status == "V" && mt.Trn_Date < periodEnd && mt.BrCode == brCode
                              group mt by mt.Mem_Id into g
                              select new { MemId = g.Key, Balance = g.Sum(x => x.Rpt_Amt) - g.Sum(x => x.Pmt_Amt) }).AsNoTracking().ToListAsync();
            return rows.ToDictionary(r => r.MemId, r => r.Balance);
        }

        public async Task<List<PersonalRegisterLoanTotals>> GetRegisterLoanTotalsAsync(IEnumerable<decimal> memIds, DateTime asOnDate, string brCode)
        {
            var ids = memIds.Distinct().ToList();
            DateTime periodEnd = asOnDate.Date.AddDays(1);
            return await (from t in CSISContext.Loan_Trn
                          join lm in CSISContext.Loan_Master on t.Loan_Id equals lm.Loan_Id
                          join ls in CSISContext.Loan_Schemes on lm.Scheme_Id equals ls.Scheme_Id
                          where ids.Contains(lm.Mem_Id) && !lm.Loan_Delete && !t.TrnTr_Delete && t.Voc_Status == "V" && t.Trn_Date < periodEnd
                                && t.BrCode == brCode && lm.BrCode == brCode && ls.BrCode == brCode
                          group t by new { lm.Mem_Id, lm.Loan_Id, lm.Loan_No, ls.Scheme_Name, lm.San_Date, lm.Prl_Prd, lm.Inst_Amt } into g
                          select new PersonalRegisterLoanTotals
                          {
                              Mem_Id = g.Key.Mem_Id, Loan_Id = g.Key.Loan_Id, Loan_No = g.Key.Loan_No, SchemeName = g.Key.Scheme_Name,
                              SanctionDate = g.Key.San_Date, Period = g.Key.Prl_Prd, Instalment = g.Key.Inst_Amt,
                              Disbursed = g.Sum(x => x.Disb_Amt), PrincipalCollected = g.Sum(x => x.PrlColl_Amt),
                              PrincipalScheduled = g.Sum(x => x.Prl_Sched),
                              InterestCharged = g.Sum(x => x.IntCalc_Amt), InterestCollected = g.Sum(x => x.IntColl_Amt),
                              PenalCharged = g.Sum(x => x.PICalc_Amt), PenalCollected = g.Sum(x => x.PIColl_Amt),
                              Demanded = g.Count(x => x.Prl_Sched > 0)
                          }).AsNoTracking().ToListAsync();
        }

        public async Task<List<PersonalRegisterMember>> GetRegisterDependantsAsync(IEnumerable<decimal> suretyIds, string brCode)
        {
            var ids = suretyIds.Distinct().ToList();
            return await (from mm in CSISContext.mem_master
                          where ids.Contains(mm.suretymem_id) && mm.brcode == brCode && !mm.memberdelete
                          orderby mm.memberno
                          select new PersonalRegisterMember
                          {
                              Mem_Id = mm.mem_id, MemberNo = mm.memberno, PerNo = mm.perno, MemberName = mm.membername,
                              TokenNo = mm.tickettokengangno, SuretyMem_Id = mm.suretymem_id
                          }).AsNoTracking().ToListAsync();
        }

        public async Task<List<rptMemberCancellation>> GetMemberCancellation(DateTime fromDate, DateTime toDate, string brCode)
        {
            List<rptMemberCancellation> memTrnList = new List<rptMemberCancellation>();
            try
            {
                decimal cashLedId = CSISContext.Map_General.Where(x => x.BrCode == brCode).Select(x => x.Cash_Led_Id).FirstOrDefault();

                // Vouchers in the period that carry a share-capital refund line (status "DP").
                var cancelVocIds = from v in CSISContext.Fin_Voucher
                                   where !v.Voc_Delete && v.BrCode == brCode && v.Voc_Status == "V"
                                         && v.Voc_Date >= fromDate && v.Voc_Date <= toDate
                                         && CSISContext.Fin_Voucher_Trn.Any(t => t.Voc_Id == v.Voc_Id && t.Status == "DP"
                                                                                  && t.BrCode == brCode && t.Voc_Status == "V")
                                   select v.Voc_Id;

                var memTrnListTmp = await (from fv in CSISContext.Fin_Voucher
                                           join mm in CSISContext.mem_master on fv.Mem_Id equals mm.mem_id
                                           join fvt in CSISContext.Fin_Voucher_Trn on fv.Voc_Id equals fvt.Voc_Id
                                           // optional rows: filter inside the join so a missing row keeps the voucher
                                           join gvb in CSISContext.Fin_Voucher_Bank.Where(b => b.BrCode == brCode && b.Voc_Status == "V")
                                               on fv.Voc_Id equals gvb.Voc_Id into gj
                                           from gvb in gj.DefaultIfEmpty()
                                           join fl in CSISContext.Fin_Ledger.Where(l => l.BrCode == brCode)
                                               on fvt.Led_Id equals fl.Led_Id into flj
                                           from fl in flj.DefaultIfEmpty()
                                           where cancelVocIds.Contains(fv.Voc_Id)
                                                 && fv.BrCode == brCode && fv.Voc_Status == "V"
                                                 && mm.brcode == brCode
                                                 && fvt.BrCode == brCode && fvt.Voc_Status == "V" && !fvt.FinVocTr_Delete
                                                 && fvt.Led_Id != cashLedId
                                                 && !CSISContext.Map_Banks.Where(mb => mb.BrCode == brCode).Select(mb => mb.Led_Id).Contains(fvt.Led_Id)
                                           orderby mm.memberno ascending
                                           select new rptMemberCancellation
                                           {
                                               Mem_Id = mm.mem_id,
                                               MemberNo = mm.memberno,
                                               PerNo = mm.perno,
                                               MemberName = mm.membername,
                                               Token_PersonNo = mm.token_personno,
                                               Fvb_Cheque_No = gvb.Fvb_Cheque_No,
                                               Fvb_Cheque_Date = gvb.Fvb_Cheque_Date,
                                               Voc_Rpt = fvt.Voc_Rpt,
                                               Voc_Pmt = fvt.Voc_Pmt,
                                               Led_Name = fl.Led_Name
                                           }).ToListAsync();
                if (memTrnListTmp != null) memTrnList = memTrnListTmp;
            }
            catch (Exception)
            {
                throw;
            }
            return memTrnList;
        }

        /// <summary>
        /// Every valid line of the cancellation vouchers dated fromDate..toDate, cash and bank lines included, for Print PDF
        /// and Download Excel (report 9). A cancellation voucher is one carrying a valid "DP" line, as in
        /// <see cref="GetMemberCancellation"/>. Settlement marks the lines through which the member is paid: the cash
        /// ledger, a bank ledger, or a receipt into the member suspense creditor (status "GB"). Cheque details come from
        /// the voucher's first bank row, looked up on their own so that several bank rows never repeat a voucher's lines.
        /// </summary>
        public async Task<List<rptMemberCancellation>> GetMemberCancellationVouchersAsync(DateTime fromDate, DateTime toDate, string brCode)
        {
            DateTime periodStart = fromDate.Date, periodEnd = toDate.Date.AddDays(1);
            decimal cashLedId = await (from mg in CSISContext.Map_General where mg.BrCode == brCode select mg.Cash_Led_Id).FirstOrDefaultAsync();
            var bankLedIds = (await (from mb in CSISContext.Map_Banks where mb.BrCode == brCode select mb.Led_Id).ToListAsync()).ToHashSet();

            var vouchers = from v in CSISContext.Fin_Voucher
                           where !v.Voc_Delete && v.BrCode == brCode && v.Voc_Status == "V"
                                 && v.Voc_Date >= periodStart && v.Voc_Date < periodEnd
                                 && CSISContext.Fin_Voucher_Trn.Any(t => t.Voc_Id == v.Voc_Id && t.Status == "DP" && !t.FinVocTr_Delete
                                                                         && t.BrCode == brCode && t.Voc_Status == "V")
                           select v;

            var lines = await (from fv in vouchers
                               join mm in CSISContext.mem_master on fv.Mem_Id equals mm.mem_id
                               join fvt in CSISContext.Fin_Voucher_Trn on fv.Voc_Id equals fvt.Voc_Id
                               join fl in CSISContext.Fin_Ledger.Where(l => l.BrCode == brCode) on fvt.Led_Id equals fl.Led_Id into flj
                               from fl in flj.DefaultIfEmpty()
                               where mm.brcode == brCode && fvt.BrCode == brCode && fvt.Voc_Status == "V" && !fvt.FinVocTr_Delete
                               orderby fv.Voc_Date, fv.Voc_Id, fvt.Voc_Trn_Id
                               select new rptMemberCancellation
                               {
                                   Mem_Id = mm.mem_id,
                                   MemberNo = mm.memberno,
                                   PerNo = mm.perno,
                                   MemberName = mm.membername,
                                   Token_PersonNo = mm.token_personno,
                                   Voc_Id = fv.Voc_Id,
                                   Voc_No = fv.Voc_No,
                                   Voc_Date = fv.Voc_Date,
                                   Led_Id = fvt.Led_Id,
                                   Led_Name = fl.Led_Name,
                                   Status = fvt.Status,
                                   Voc_Rpt = fvt.Voc_Rpt,
                                   Voc_Pmt = fvt.Voc_Pmt
                               }).AsNoTracking().ToListAsync();
            if (lines.Count == 0) return lines;

            var voucherIds = lines.Select(l => l.Voc_Id).Distinct().ToList();
            var cheques = (await (from b in CSISContext.Fin_Voucher_Bank
                                  where voucherIds.Contains(b.Voc_Id) && b.BrCode == brCode && b.Voc_Status == "V" && !b.Fvb_Delete
                                  orderby b.Voc_Id, b.Fvb_Id
                                  select new { b.Voc_Id, b.Fvb_Cheque_No, b.Fvb_Cheque_Date }).AsNoTracking().ToListAsync())
                          .GroupBy(b => b.Voc_Id).ToDictionary(g => g.Key, g => g.First());

            foreach (var line in lines)
            {
                line.Settlement = cashLedId != 0 && line.Led_Id == cashLedId ? "Cash"
                    : bankLedIds.Contains(line.Led_Id) ? "Bank"
                    : line.Status == "GB" && line.Voc_Rpt > 0 ? "Suspense"
                    : null;
                if (line.Settlement == "Bank" && cheques.TryGetValue(line.Voc_Id, out var cheque))
                {
                    line.Fvb_Cheque_No = cheque.Fvb_Cheque_No;
                    line.Fvb_Cheque_Date = cheque.Fvb_Cheque_Date;
                }
            }
            return lines;
        }

        public async Task<List<rptMemberList>> GetMemberList(DateTime asOnDate, List<int> memberTypeList, int memberStatus, string brCode)
        {
            List<rptMemberList> memList = new List<rptMemberList>();
            try
            {
                // No Bank_Master join: nothing used it, and a bank name listed twice there listed its members twice.
                var memListTmp = await (from mm in CSISContext.mem_master
                                        join ra in CSISContext.Refer_Area.Where(r => r.BrCode == brCode) on mm.prearea_id equals ra.Area_Id into areaJoin
                                        from ra in areaJoin.DefaultIfEmpty()
                                        where mm.memberdelete == false &&
                                              memberTypeList.Contains(mm.membertype) &&
                                              (mm.memberstatus == memberStatus || (memberStatus == 3 && (mm.memberstatus == 1 || mm.memberstatus == 2))) &&
                                              //memberStatusList.Contains(mm.memberstatus) &&
                                              mm.isaccountclosed == false &&
                                              (mm.admissiondate == null || mm.admissiondate <= asOnDate)
                                              && mm.brcode == brCode

                                        orderby mm.membertype, mm.memberno
                                        select new rptMemberList
                                        {
                                            Mem_Id = mm.mem_id,
                                            MemberNo = mm.memberno,
                                            MemberType = mm.membertype,
                                            PerNo = mm.perno,
                                            MemberName = mm.membername,
                                            FatherName = mm.fathername,
                                            Gender = mm.gender,
                                            PreAdd1 = mm.preadd1,
                                            PreAdd2 = mm.preadd2,
                                            PreAdd3 = mm.preadd3,
                                            PrePin = mm.prepin,
                                            AreaName = ra.Area_Name, // Corrected this line
                                            SBAccountNo = mm.sbaccountno,
                                            BankName = mm.bankname, // Keep BankName from Mem_Master
                                            IFSCCode = mm.ifsccode,
                                            GPF_No = mm.gpf_no,
                                            PANNo = mm.panno,
                                            AadharNo = mm.aadharno,
                                            Address = mm.preadd1 + " " + mm.preadd2 + " " + mm.preadd3 //Combined Address
                                        }).AsNoTracking().ToListAsync();
                foreach (var mem in memListTmp)
                {
                    if (mem.Gender == 1)
                        mem.GenderName = "Male";
                    else
                        mem.GenderName = "Female";
                    if (mem.MemberType == 1)
                        mem.MemberTypeName = "A-Class Member";
                    if (mem.MemberType == 2)
                        mem.MemberTypeName = "Associate Member";
                    if (mem.PreAdd1 != null)
                        mem.Address = mem.PreAdd1;
                    if (mem.PreAdd2 != null)
                        if (mem.PreAdd2.Length > 0)
                            mem.Address += ", " + mem.PreAdd2;
                    if (mem.PreAdd3 != null)
                        if (mem.PreAdd3.Length > 0)
                            mem.Address += ", " + mem.PreAdd3;
                    if (mem.PrePin != null)
                        if (mem.PrePin.Length > 0)
                            mem.Address += ", " + mem.PrePin;
                    if (mem.AreaName != null)
                        if (mem.AreaName.Length > 0)
                            mem.Address += ", " + mem.AreaName;
                }
                if (memListTmp != null) memList = memListTmp;
            }
            catch (Exception)
            {
                throw;
            }
            return memList;
        }

        public async Task<List<rptMemberRegister>> GetMemberRegisterMembersAsync(string fromMemNo, string toMemNo, string brCode)
        {
            return await (from mm in CSISContext.mem_master
                          join ra in CSISContext.Refer_Area.Where(a => a.BrCode == brCode) on mm.prearea_id equals ra.Area_Id into ra_join
                          from ra in ra_join.DefaultIfEmpty()
                          where mm.brcode == brCode && !mm.memberdelete
                                && mm.memberno!.CompareTo(fromMemNo) >= 0 && mm.memberno!.CompareTo(toMemNo) <= 0
                          orderby mm.memberno
                          select new rptMemberRegister
                          {
                              Mem_Id = mm.mem_id,
                              MemberNo = mm.memberno,
                              PerNo = mm.perno,
                              Token_PersonNo = mm.token_personno,
                              MemberName = mm.membername,
                              FatherName = mm.fathername,
                              Dob = mm.dob,
                              Age = mm.age,
                              AdmissionDate = mm.admissiondate,
                              MemberType = mm.membertype,
                              MemberStatus = mm.memberstatus,
                              MemberStatusName = mm.isaccountclosed ? "Cancelled" : mm.ismemexpired ? "Expired" : null,
                              PreAdd1 = mm.preadd1,
                              PreAdd2 = mm.preadd2,
                              PreAdd3 = mm.preadd3,
                              PrePin = mm.prepin,
                              Area_Name = ra.Area_Name,
                              MobileNo = mm.mobileno,
                              PANNo = mm.panno,
                              AadharNo = mm.aadharno,
                              SmartCardNo = mm.smartcardno,
                              NomineeName = mm.nomineename,
                              NomineeRelationship = mm.nomineerelationship,
                              MemberPhoto = mm.memberphoto
                          }).AsNoTracking().ToListAsync();
        }

        public async Task<List<MemberRegisterTrn>> GetMemberRegisterTransactionsAsync(IEnumerable<decimal> memIds, string brCode)
        {
            var ids = memIds.Distinct().ToList();
            return await (from mt in CSISContext.Mem_Trn
                          where ids.Contains(mt.Mem_Id) && mt.BrCode == brCode && mt.Trn_Type == 3
                                && !mt.MemTrn_Delete && mt.Voc_Status == "V"
                          orderby mt.Mem_Id, mt.Trn_Date, mt.Trn_SlNo, mt.Mem_Trn_Id
                          select new MemberRegisterTrn
                          {
                              Mem_Id = mt.Mem_Id,
                              Trn_Date = mt.Trn_Date,
                              Rpt_Amt = mt.Rpt_Amt,
                              Pmt_Amt = mt.Pmt_Amt,
                              IntCalc_Amt = mt.IntCalc_Amt,
                              IntCalc_Date = mt.IntCalc_Date,
                              IntPaid_Amt = mt.IntPaid_Amt
                          }).AsNoTracking().ToListAsync();
        }

        /// <summary>
        /// Members (voters list, report 121) whose valid share capital as on asOnDate is at least minimumSCBalance, with
        /// that balance. The balances come from one grouped mem_trn query joined in: the old correlated subquery scanned
        /// mem_trn once per member (mem_trn has no index on mem_id) and took seconds where this takes milliseconds.
        /// </summary>
        public async Task<List<rptMemberVoutersList>> GetMemberVoutersList(DateTime asOnDate, List<int> memberTypeList, List<int> memberStatusList, int minimumSCBalance, string brCode)
        {
            List<rptMemberVoutersList> memList = new List<rptMemberVoutersList>();
            DateTime periodEnd = asOnDate.Date.AddDays(1);
            var shareCapital = from mt in CSISContext.Mem_Trn
                               where mt.BrCode == brCode && !mt.MemTrn_Delete && mt.Voc_Status == "V"
                                     && mt.Trn_Type == 3 && mt.Trn_Date < periodEnd
                               group mt by mt.Mem_Id into g
                               select new { Mem_Id = g.Key, Balance = g.Sum(x => x.Rpt_Amt) - g.Sum(x => x.Pmt_Amt) };
            try
            {
                var memListTmp = await (from mm in CSISContext.mem_master
                                        join sc in shareCapital on mm.mem_id equals sc.Mem_Id
                                        join rdCaste in CSISContext.Refer_Data.Where(r => r.BrCode == brCode) on mm.caste_id equals rdCaste.ReferId into casteJoin
                                        from rdCaste in casteJoin.DefaultIfEmpty()
                                        join rdCommunity in CSISContext.Refer_Data.Where(r => r.BrCode == brCode) on mm.comm_id equals rdCommunity.ReferId into communityJoin
                                        from rdCommunity in communityJoin.DefaultIfEmpty()
                                        join area in CSISContext.Refer_Area.Where(r => r.BrCode == brCode) on mm.prearea_id equals area.Area_Id into areaJoin
                                        from area in areaJoin.DefaultIfEmpty()
                                        where mm.memberdelete == false &&
                                              memberTypeList.Contains(mm.membertype) &&
                                              memberStatusList.Contains(mm.memberstatus) &&
                                              sc.Balance >= minimumSCBalance
                                            && mm.brcode == brCode
                                        orderby mm.membertype, mm.memberno
                                        select new rptMemberVoutersList
                                        {
                                            Mem_Id = mm.mem_id,
                                            MemberType = mm.membertype,
                                            MemberNo = mm.memberno,
                                            MemberName = mm.membername,
                                            FatherName = mm.fathername,
                                            PerNo = mm.perno,
                                            Gender = mm.gender,
                                            GenderName = mm.gender == 1 ? "Male" : "Female",
                                            Admissiondate = mm.admissiondate,
                                            Dob = mm.dob,
                                            MobileNo = mm.mobileno,
                                            PreAdd1 = mm.preadd1,
                                            PreAdd2 = mm.preadd2,
                                            PreAdd3 = mm.preadd3,
                                            PrePin = mm.prepin,
                                            AreaName = area.Area_Name,
                                            Address = (string.IsNullOrEmpty(mm.preadd1) ? "" : mm.preadd1) +
                                                      (string.IsNullOrEmpty(mm.preadd2) ? "" : "," + mm.preadd2) +
                                                      (string.IsNullOrEmpty(mm.preadd3) ? "" : "," + mm.preadd3) +
                                                      (string.IsNullOrEmpty(mm.prepin) ? "" : "," + mm.prepin),
                                            SBAccountNo = mm.sbaccountno,
                                            BankName = mm.bankname,
                                            IFSCCode = mm.ifsccode,
                                            GPF_No = mm.gpf_no,
                                            PANNo = mm.panno,
                                            SmartCardNo = mm.smartcardno,
                                            AadharNo = mm.aadharno,
                                            Caste = rdCaste.ReferName,
                                            Community = rdCommunity.ReferName,
                                            memberStatus = mm.memberstatus, //Added MemberStatus
                                            ShareCapital = sc.Balance
                                        }).AsNoTracking().ToListAsync();
                if (memListTmp != null) memList = memListTmp;
            }
            catch (Exception)
            {
                throw;
            }
            return memList;
        }

        /// <summary>
        /// Members' address list (report 140). memberStatus 1 = active, 2 = non-active, 3 = both.
        /// Only members with a positive share-capital balance are listed, as in TSIS.
        /// </summary>
        public async Task<List<rptMemberVoutersList>> GetMemberAddress(List<int> memberTypeList, int memberStatus, string brCode)
        {
            var statuses = memberStatus == 3 ? new List<int> { 1, 2 } : new List<int> { memberStatus };
            return await (from mm in CSISContext.mem_master
                          join mt in CSISContext.Mem_Trn on mm.mem_id equals mt.Mem_Id
                          join rdCaste in CSISContext.Refer_Data.Where(r => r.BrCode == brCode) on mm.caste_id equals rdCaste.ReferId into rdCaste_join
                          from rdCaste in rdCaste_join.DefaultIfEmpty()
                          join rdComm in CSISContext.Refer_Data.Where(r => r.BrCode == brCode) on mm.comm_id equals rdComm.ReferId into rdComm_join
                          from rdComm in rdComm_join.DefaultIfEmpty()
                          join area in CSISContext.Refer_Area.Where(a => a.BrCode == brCode) on mm.prearea_id equals area.Area_Id into area_join
                          from area in area_join.DefaultIfEmpty()
                          where mm.brcode == brCode && mt.BrCode == brCode &&
                                !mm.memberdelete && !mm.isaccountclosed && !mt.MemTrn_Delete &&
                                memberTypeList.Contains(mm.membertype) &&
                                statuses.Contains(mm.memberstatus)
                          group new { mm, mt, rdCaste, rdComm, area } by new
                          {
                              mm.mem_id, mm.memberno, mm.membername, mm.fathername, mm.perno, mm.token_personno,
                              mm.gender, mm.admissiondate, mm.dob, mm.preadd1, mm.preadd2, mm.preadd3, mm.prepin,
                              mm.mobileno, area.Area_Name, mm.smartcardno, mm.aadharno,
                              CasteName = rdCaste.ReferName, CommunityName = rdComm.ReferName,
                              mm.bankname, mm.ifsccode, mm.gpf_no, mm.panno, mm.membertype, mm.memberstatus
                          } into g
                          where g.Sum(x => x.mt.Rpt_Amt) - g.Sum(x => x.mt.Pmt_Amt) > 0
                          orderby g.Key.membertype, g.Key.memberno
                          select new rptMemberVoutersList
                          {
                              Mem_Id = g.Key.mem_id,
                              MemberType = g.Key.membertype,
                              memberStatus = g.Key.memberstatus,
                              MemberNo = g.Key.memberno,
                              MemberName = g.Key.membername,
                              FatherName = g.Key.fathername,
                              PerNo = g.Key.perno,
                              Token_PersonNo = g.Key.token_personno,
                              Gender = g.Key.gender,
                              GenderName = g.Key.gender == 1 ? "Male" : "Female",
                              Admissiondate = g.Key.admissiondate,
                              Dob = g.Key.dob,
                              PreAdd1 = g.Key.preadd1,
                              PreAdd2 = g.Key.preadd2,
                              PreAdd3 = g.Key.preadd3,
                              PrePin = g.Key.prepin,
                              Address = (g.Key.preadd1 != null && g.Key.preadd1.Length > 0 ? g.Key.preadd1 : "") +
                                        (g.Key.preadd2 != null && g.Key.preadd2.Length > 0 ? "," + g.Key.preadd2 : "") +
                                        (g.Key.preadd3 != null && g.Key.preadd3.Length > 0 ? "," + g.Key.preadd3 : "") +
                                        (g.Key.prepin != null && g.Key.prepin.Length > 0 ? "," + g.Key.prepin : ""),
                              MobileNo = g.Key.mobileno,
                              AreaName = g.Key.Area_Name,
                              SmartCardNo = g.Key.smartcardno,
                              AadharNo = g.Key.aadharno,
                              Caste = g.Key.CasteName,
                              Community = g.Key.CommunityName,
                              BankName = g.Key.bankname,
                              IFSCCode = g.Key.ifsccode,
                              GPF_No = g.Key.gpf_no,
                              PANNo = g.Key.panno
                          }).ToListAsync();
        }

        public async Task<List<rptMemberNewAdmission>> GetRptNewMembers(DateTime fromDate, DateTime toDate, string brCode)
        {
            List<rptMemberNewAdmission> memTrnList = new List<rptMemberNewAdmission>();
            try
            {
                var memTrnListTmp = await (from mt in CSISContext.Mem_Trn
                                           join mm in CSISContext.mem_master on mt.Mem_Id equals mm.mem_id
                                           where mt.Trn_Type == 3 &&
                                                 mm.admissiondate >= fromDate &&
                                                 mm.admissiondate <= toDate &&
                                                 mt.MemTrn_Delete == false && mt.BrCode == brCode && mt.Voc_Status == "V" &&
                                                 mm.brcode == brCode

                                           orderby mm.memberno
                                           select new rptMemberNewAdmission
                                           {
                                               Mem_Id = mm.mem_id,
                                               MemberNo = mm.memberno,
                                               MemberName = mm.membername,
                                               PerNo = mm.perno,
                                               FatherName = mm.fathername,
                                               AdmissionDate = mm.admissiondate,
                                               Trn_Date = mt.Trn_Date,
                                               Rpt_Amt = mt.Rpt_Amt
                                           }).ToListAsync();
                if (memTrnListTmp != null) memTrnList = memTrnListTmp;
            }
            catch (Exception)
            {
                throw;
            }
            return memTrnList;
        }

        public async Task<List<rptMemberKYC>> GetMemberKYC(decimal memId, string brCode)
        {
            List<rptMemberKYC> kyc = new List<rptMemberKYC>();
            try
            {
                var kycTmp = await (from mm in CSISContext.mem_master
                                    join presentArea in CSISContext.Refer_Area on mm.prearea_id equals presentArea.Area_Id into presentArea_join
                                    from presentArea in presentArea_join.DefaultIfEmpty()
                                    join permanentArea in CSISContext.Refer_Area on mm.perarea_id equals permanentArea.Area_Id into permanentArea_join
                                    from permanentArea in permanentArea_join.DefaultIfEmpty()
                                    where mm.mem_id == memId
                                    && mm.brcode == brCode
                                    && mm.memberdelete == false
                                    select new rptMemberKYC
                                    {
                                        Mem_Id = mm.mem_id,
                                        MemberNo = mm.memberno,
                                        PerNo = mm.perno,
                                        MemberName = mm.membername,
                                        FatherName = mm.fathername,
                                        Dob = mm.dob,
                                        Age = DateTime.Now.Year - mm.dob!.Value.Year, // Approximate age calculation
                                        Gender = mm.gender == 1 ? "MALE" : "FEMALE",
                                        PresentAddress = (mm.preadd1 != null && mm.preadd1!.Length > 0 ? mm.preadd1 : "") +
                                                         (mm.preadd2 != null && mm.preadd2!.Length > 0 ? "," + mm.preadd2 : "") +
                                                         (mm.preadd3 != null && mm.preadd3!.Length > 0 ? "," + mm.preadd3 : "") +
                                                         (mm.prepin != null && mm.prepin!.Length > 0 ? "," + mm.prepin : ""),
                                        PermanentAddress = (mm.peradd1 != null && mm.peradd1!.Length > 0 ? mm.peradd1 : "") +
                                                           (mm.peradd2 != null && mm.peradd2!.Length > 0 ? "," + mm.peradd2 : "") +
                                                           (mm.peradd3 != null && mm.peradd3!.Length > 0 ? "," + mm.peradd3 : "") +
                                                           (mm.perpin != null && mm.perpin!.Length > 0 ? "," + mm.perpin : ""),
                                        Present_area_name = presentArea.Area_Name,
                                        Permenent_area_name = permanentArea.Area_Name,
                                        Present_Pin = mm.prepin,
                                        Permanent_Pin = mm.perpin,
                                        State = "TAMIL NADU",
                                        Country = "INDIA",
                                        MobileNo = mm.mobileno,
                                        EMailId = mm.emailid,
                                        PANNo = mm.panno,
                                        AadharNo = mm.aadharno,
                                        SmartCardNo = mm.smartcardno,
                                        ProofOfIdentity = (mm.panno != null && mm.panno!.Length > 0 ? "PAN" : "") +
                                                          (mm.aadharno != null && mm.aadharno!.Length > 0 ? (mm.panno != null && mm.panno!.Length > 0 ? " / AADHAR CARD" : "AADHAR CARD") : "") +
                                                          (mm.smartcardno != null && mm.smartcardno!.Length > 0 ? ((mm.smartcardno != null && mm.smartcardno!.Length > 0) && (mm.aadharno != null && mm.aadharno!.Length > 0) ? " / SMART CARD NO" : "SMART CARD NO") : ""),
                                        memberphoto = mm.memberphoto // Assuming PhotoImage maps to memberphoto
                                    }).ToListAsync();
                if (kycTmp != null) kyc = kycTmp;
            }
            catch (Exception)
            {
                throw;
            }
            return kyc;
        }


    }
}
