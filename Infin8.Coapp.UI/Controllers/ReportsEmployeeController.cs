using Infin8.Coapp.Reporting;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.UI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [ReportExport]
    public class ReportsEmployeeController : ControllerBase
    {
        private readonly IReportsHandler _reportHandler;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly IReportsEmployeeHandler _reportsEmployeeHandler;
        private readonly IGeneralHandler _generalHandler;
        string societyName = "";
        private readonly ReportOutput _output;
        public ReportsEmployeeController(ReportOutput output, IReportsHandler reportsHandler,
            IWebHostEnvironment webHostEnvironment,
            IReportsEmployeeHandler  reportsEmployeeHandler,
            IGeneralHandler generalHandler )
        {
            _output = output;
            _reportHandler = reportsHandler;
            _webHostEnvironment = webHostEnvironment;
            _reportsEmployeeHandler = reportsEmployeeHandler;
            _generalHandler = generalHandler;
        }

        [HttpPost]
        [Route("Print_PayBillOfficeNote")]
        public async Task<FileContentResult> Print_PayBillOfficeNote(rptReportEmployeeObject rptObject)
        {
            Reports_Master report = new Reports_Master();
            byte[] pdfAsBytes = Array.Empty<byte>();
            string reportHeader = "";
            try
            {
                societyName = await _generalHandler.GetSocietyName(rptObject.BrCode!);
                List<rptEmpPayBill> payList = new();
               
                report = await _reportHandler.GetReportNameWithSignature(rptObject.ReportId);
                var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));

                reportHeader = rptObject.ReportId == 66 ? "PAY BILL" : "OFFICE NOTE";
                var payBillData = await _reportsEmployeeHandler.GetEmpPayBill(rptObject.Emp_Id, rptObject.Pay_Id, rptObject.BrCode!);
                if (payBillData != null && payBillData.Any())
                {
                    payList = payBillData.ToList();
                }
                var parameters = new[]
                {
                    new ReportParameter("paramSocietyName", societyName ) ,
                    new ReportParameter("paramReportHeader", reportHeader ) 
                };

                pdfAsBytes = _output.Render(path, parameters,
                    new ReportDataSource("Ds_EmpPayBill", payList));
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
            }

            return CreatePDFAsBytes(pdfAsBytes);
        }

        [HttpPost]
        [Route("Print_PFRegister")]
        public async Task<FileContentResult> Print_PFRegister(rptReportEmployeeObject rptObject)
        {
            Reports_Master report = new Reports_Master();
            byte[] pdfAsBytes = Array.Empty<byte>();
            string reportHeader = "";
            try
            {
                societyName = await _generalHandler.GetSocietyName(rptObject.BrCode!);
                List<rptEmpPF> pfList = new List<rptEmpPF>();
                string roiList = "";
                report = await _reportHandler.GetReportNameWithSignature(rptObject.ReportId);
                var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
                (var resultPFList ,var resultRoiList )  = await _reportsEmployeeHandler.GetEmpPFLedger(rptObject.Emp_Id , rptObject.FromDate, rptObject.ToDate ,rptObject.BrCode! );
                if (resultPFList != null && resultPFList.Any())
                {
                    pfList = resultPFList.ToList();
                }
                if (resultRoiList != null)
                {
                    roiList = resultRoiList;
                }
                foreach (var pf in pfList)
                {
                    pf.Total_Balance = pf.Pf_Balance + pf.Bpf_Balance;
                }
                var pfFirst = pfList.FirstOrDefault();
                reportHeader = "Providend Fund Register for " + pfFirst?.MemberName + " From " + rptObject.FromDate.ToString("dd-MM-yyyy") + " to " + rptObject.ToDate.ToString("dd-MM-yyyy");
                var parameters = new[]
                {
                    new ReportParameter("paramSocietyName", societyName ) ,
                    new ReportParameter("paramReportHeader", reportHeader ),
                    new ReportParameter("paramRoiList", roiList )
                };

                pdfAsBytes = _output.Render(path, parameters,
                    new ReportDataSource("Ds_EmpPFRegister", pfList));
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
            }
            return CreatePDFAsBytes(pdfAsBytes);
        }

        [HttpPost]
        [Route("Print_OneYearPayBill")]
        public async Task<FileContentResult> Print_OneYearPayBill(rptReportEmployeeObject rptObject)
        {
            Reports_Master report = new Reports_Master();
            byte[] pdfAsBytes = Array.Empty<byte>();
            string reportHeader = "";
            try
            {
                societyName = await _generalHandler.GetSocietyName(rptObject.BrCode!);
                List<rptEmp12MonthsSalary> payList = new();
                //string roiList = "";
                report = await _reportHandler.GetReportNameWithSignature(rptObject.ReportId);
                var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
                var result= await _reportsEmployeeHandler.GetEmployee12MonthsSalary(rptObject.FromDate, rptObject.ToDate, rptObject.BrCode!);
                if (result != null && result.Any())
                {
                    payList = result.ToList();
                }
                reportHeader = "Salary for the Period From " + rptObject.FromDate .ToString("dd-MM-yyyy") + " to " + rptObject.ToDate.ToString("dd-MM-yyyy");
                
                var parameters = new[]
                {
                    new ReportParameter("paramSocietyName", societyName ) ,
                    new ReportParameter("paramReportHeader", reportHeader )
                };

                pdfAsBytes = _output.Render(path, parameters,
                    new ReportDataSource("Ds_SalaryForTheYear", payList));
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
            }
            return CreatePDFAsBytes(pdfAsBytes);
        }

        #region Create PDF AS Bytes
        private FileContentResult CreatePDFAsBytes(byte[] pdfAsBytes)
        {
            try
            {
                //var PDFDoc = File(pdfAsBytes, "application/pdf", "report.pdf");
                return File(pdfAsBytes, "application/pdf");
            }
            catch (Exception)
            {
                return File(Array.Empty<byte>(), "application/pdf");
            }
        }
        #endregion 
    }
}
