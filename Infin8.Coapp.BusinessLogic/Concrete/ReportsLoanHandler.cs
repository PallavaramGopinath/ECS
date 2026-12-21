using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;
using Microsoft.ReportingServices.ReportProcessing.ReportObjectModel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class ReportsLoanHandler : IReportsLoanHandler
    {
        readonly IUnitOfWork _unitOfWork;
        readonly ICreateReportsHandler _createReportsHandler;
        public ReportsLoanHandler(IUnitOfWork unitOfWork, ICreateReportsHandler createReportsHandler)
        {
            _unitOfWork = unitOfWork;
            _createReportsHandler = createReportsHandler;
        }

        public async Task<List<rptLoanLedger>> GetLoanLedger(List<decimal> loanIdList, DateTime fromDate, DateTime toDate,string brCode)
        {
            var rows = await _unitOfWork.ReportsLoan.GetLoanLedger(loanIdList, fromDate, toDate, brCode);
            var balances = await new EcsDepositInterestHandler(_unitOfWork)
                .LoansAsync(brCode,DateOnly.FromDateTime(toDate),loanIdList.ToArray());
            var byLoan = rows.ToLookup(x=>x.Loan_Id);
            foreach(var group in balances.GroupBy(x=>x.Account))
                if (byLoan[group.Key].LastOrDefault() is { } last) last.Interest=group.ToList();
            return rows;
        }
        public async Task<byte[]> GetLoanOutstandingWithAgewise(string datasetName, DateTime toDate, int loanType,string brCode, FileStream reportStream, Dictionary<string, string> parameters)
        {
            var rptResult =  await _unitOfWork.ReportsLoan.GetLoanOutstandingWithAgewise(toDate, loanType,brCode );
            var rptResultEnumerable = rptResult as IEnumerable<rptLoanOutstanding> ?? rptResult.ToList();
            var pdfAsBytes = _createReportsHandler.CreateLocalReport(datasetName, reportStream, rptResultEnumerable, parameters);
            return pdfAsBytes;
        }

        public async Task<byte[]> GetLoanOutstanding(string datasetName, DateTime toDate, int loanType, string brCode, FileStream reportStream, Dictionary<string, string> parameters)
        {
            var rptResult = await _unitOfWork.ReportsLoan.GetLoanOutstanding(toDate, loanType, brCode);
            var rptResultEnumerable = rptResult as IEnumerable<rptLoanOutstanding> ?? rptResult.ToList();
            var pdfAsBytes = _createReportsHandler.CreateLocalReport(datasetName, reportStream, rptResultEnumerable, parameters);
            return pdfAsBytes;
        }
        public async Task<byte[]> GetLoanLedgerToPrint(string datasetName, List<decimal> loanIdList, DateTime fromDate, DateTime toDate, string brCode, FileStream reportStream, Dictionary<string, string> parameters)
        {
            var rows = await _unitOfWork.ReportsLoan.GetLoanLedger(loanIdList, fromDate, toDate, brCode);
            return _createReportsHandler.CreateLocalReport(datasetName, reportStream, rows, parameters);
        }

        public Task<List<DtoLoanNo>> GetMemberLoansAsync(decimal memId, int loanType, string brCode) =>
            _unitOfWork.ReportsLoan.GetMemberLoansAsync(memId, loanType, brCode);

        public async Task<byte[]> GetLoanDisbursementToPrint(string datasetName, DateTime fromDate, DateTime toDate, int loanType, string brCode, FileStream reportStream, Dictionary<string, string> parameters)
        {
            var rows = await _unitOfWork.ReportsLoan.GetLoanDisbursement(fromDate, toDate, loanType, brCode);
            return _createReportsHandler.CreateLocalReport(datasetName, reportStream, rows, parameters);
        }
        public async Task<List<rptLoanDCB>> GetLoanDCB(DateTime fromDate, DateTime toDate,string brCode, int loanType)
        {
            List<rptLoanDCB> dcbList = new List<rptLoanDCB>();
            double _dueToAmt = 0;
            try
            {
                dcbList = await _unitOfWork.ReportsLoan.GetLoanDCB(fromDate, toDate,brCode, loanType);
                if (loanType == 1)
                {
                    var report=new EcsDepositInterestHandler(_unitOfWork);
                    var ids=dcbList.Select(x=>x.Loan_Id).ToArray();
                    var closing=await report.LoansAsync(brCode,DateOnly.FromDateTime(toDate),ids);
                    if (closing.Count==0) return dcbList;
                    var prior=fromDate.Date==DateTime.MinValue ? new List<InterestBalance>() :
                        await report.LoansAsync(brCode,DateOnly.FromDateTime(fromDate).AddDays(-1),ids);
                    var opening=prior.ToDictionary(x=>(x.Account,x.Head));
                    var rows=dcbList.ToDictionary(x=>x.Loan_Id);
                    foreach(var row in closing)
                        if(rows.TryGetValue(row.Account,out var loan))
                            EcsDepositInterestHandler.ApplyDue(loan,row,opening.GetValueOrDefault((row.Account,row.Head)));
                    return dcbList;
                }
                foreach (var dcb in dcbList) 
                {
                    _dueToAmt = 0;
                    _dueToAmt = await _unitOfWork.MemTrn.GetmemTrnTotalSuspenseAmount(dcb.Mem_Id, 1,brCode ); 
                    dcb.Due_To = _dueToAmt;
                }
            }
            catch (Exception)
            {
                throw;
            }
            return dcbList;
        }

        public async Task<List<rptLoanDisbursementHSIS>> GetLoanDisbursement(DateTime fromDate, DateTime toDate, int loanType,string brCode)
        {
            return await _unitOfWork.ReportsLoan.GetLoanDisbursement(fromDate, toDate, loanType,brCode );
        }
        
    }
}
