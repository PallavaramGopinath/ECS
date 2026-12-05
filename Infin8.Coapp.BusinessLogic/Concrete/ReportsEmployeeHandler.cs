using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class ReportsEmployeeHandler : IReportsEmployeeHandler
    {
        readonly IUnitOfWork _unitOfWork;
        readonly IUtilityHandler _utilityHandler;
        public ReportsEmployeeHandler(IUnitOfWork unitOfWork, IUtilityHandler utilityHandler)
        {
            _unitOfWork = unitOfWork;
            _utilityHandler = utilityHandler;
        }

        public async Task<List<rptEmp12MonthsSalary>> GetEmployee12MonthsSalary(DateTime fromDate, DateTime toDate, string brCode)
        {
            return await _unitOfWork.ReportsEmployee.GetEmployee12MonthsSalary(fromDate, toDate, brCode);
        }

        public Task<List<DropdownItem>> Employees(string branch) => _unitOfWork.ReportsEmployee.Employees(branch);
        public Task<List<DropdownItem>> SalaryMonths(decimal employee, decimal year, string branch) =>
            _unitOfWork.ReportsEmployee.SalaryMonths(employee, year, branch);

        public async Task<List<rptEmpPayBill>> GetEmpPayBill(decimal empId, decimal payId, string brCode, bool officeNote = false)
        {
            var rows = await _unitOfWork.ReportsEmployee.GetEmpPayBill(empId, payId, brCode);
            if (rows.Count > 0)
            {
                var slip = rows[0];
                var words = _utilityHandler.RupeesInWords(officeNote ? slip.Pay_Tot_Allowance + slip.Pay_PF : slip.Pay_Net);
                foreach (var row in rows) row.RsInWords = words;
            }
            return rows;
        }

        public async Task<(List<rptEmpPF> pfList, string rateList)> GetEmpPFLedger(decimal empId, DateTime fromDate, DateTime toDate,string brCode)
        {
            return await _unitOfWork.ReportsEmployee.GetEmpPFLedger(empId, fromDate, toDate, brCode);  
        }

        public async Task<List<rptLoanLedger>> GetStaffLoanLedger(List<decimal> loanIdList, DateTime fromDate, DateTime toDate, string brCode)
        {
            return await _unitOfWork.ReportsLoan.GetLoanLedger(loanIdList, fromDate, toDate, brCode);
        }

        public async Task<List<RateOfInterestVM>> GetPFRoi(DateTime fromDate, DateTime toDate,string brCode)
        {
            return await _unitOfWork.ReportsEmployee.GetPFRoi (fromDate, toDate, brCode);
        }
    }
}
