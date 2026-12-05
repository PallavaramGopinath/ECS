using Infin8.Coapp.Reporting;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.UI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [ReportExport]
    public class ReportsMemberController : ControllerBase
    {
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly IReportsMemberHandler _reportsMemberHandler;
        private readonly IReportsHandler _reportsHandler;
        private readonly IGeneralHandler _generalHandler;
        private readonly ReportOutput _output;
        public ReportsMemberController(ReportOutput output, IWebHostEnvironment webHostEnvironment, IReportsMemberHandler reportsMemberHandler,
            IReportsHandler reportsHandler, IGeneralHandler generalHandler)
        {
            _output = output;
            _webHostEnvironment = webHostEnvironment;
            _reportsMemberHandler = reportsMemberHandler;
            _reportsHandler = reportsHandler;
            _generalHandler = generalHandler;
        }

        [HttpGet]
        [Route("GetShareCapitalMemberWise/{fromDateStr}/{toDateStr}/{trnType:int}/{reportId:int}/{brCode}")]
        public async Task<byte[]> GetMemberShareCapitalMemberWise(string fromDateStr,string toDateStr, int trnType,int reportId, string brCode)
        {
            string reportHeader = "";
            switch(trnType)
            {
                case 1: /// due to
                    reportHeader = "Member Suspense Debtor Member-wise from " + fromDateStr + " to " + toDateStr;
                    break;
                case 2: /// due by 
                    reportHeader = "Member Suspense Creditor Member-wise from " + fromDateStr + " to " + toDateStr;
                    break;
                case 3: /// share capital
                    reportHeader = "Member Share capital Member-wise from " + fromDateStr + " to " + toDateStr;
                    break;
                case 5: /// staff due to
                    reportHeader = "Member Staff Suspense Debtor Staff-wise from " + fromDateStr + " to " + toDateStr;
                    break;
                case 6: /// staff due by
                    reportHeader = "Member Staff Suspense Creditor Staff-wise as on " + toDateStr;
                    break;
            }
            DateTime.TryParse(fromDateStr, out DateTime fromDate);
            DateTime.TryParse(toDateStr, out DateTime toDate);
            // Print PDF / Download Excel draw the date-wise statement directly; the RDLC print below is unchanged.
            if (_output.Format is "pdf" or "xlsx" && trnType is 1 or 2 or 3)
            {
                var statement = await _reportsHandler.GetMemberReport(reportId, brCode);
                if (statement == null) return Array.Empty<byte>();
                var bank = await _generalHandler.GetSocietyData(brCode);
                var rows = await _reportsMemberHandler.GetRptMemberTrnNew(fromDate.Date, toDate.Date, trnType, brCode);
                _output.Title = statement.ReportName?.Trim();
                return MemberTransactionStatementExport.Write(_output.Format, trnType, bank.Bank_Name ?? "", SocietyAddress(bank), brCode,
                    fromDate.Date, toDate.Date, rows, statement.FirstSignature, statement.SecondSignature, statement.ThirdSignature);
            }
            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            var societyName = await _generalHandler.GetSocietyName(brCode);
            var parameters = new Dictionary<string, string>
            {
                { "paramSocietyName", societyName },
                { "paramReportHeader",reportHeader  }
            };
            byte[] pdfAsBytes = Array.Empty<byte>();
            using (FileStream stream = System.IO.File.OpenRead(path))
            {
                pdfAsBytes = await _reportsMemberHandler.GetShareCapitalToPrintAsBytes ("Ds_MemberTrn",fromDate, toDate, trnType, brCode, stream, parameters);
            }
            var pdfReport = CreatePDFAsBytes(pdfAsBytes);
            return pdfReport;
        }

        [HttpGet]
        [Route("GetMemberTrnOS/{toDateStr}/{trnType:int}/{reportId:int}/{brCode}")]
        public async Task<byte[]> GetMemberTrnOS(string toDateStr, int trnType, int reportId, string brCode)
        {
            string reportHeader = "";
            switch (trnType)
            {
                case 3: /// Shae capital os member-wise
                    reportHeader = "Member Share Capital Member-wise as on " + toDateStr;
                    break;
                case 2: /// member suspense creditor ledger wise
                    reportHeader = "Member Suspense Creditor Ledger-wise and Member-wise as on " + toDateStr;
                    break;
                case 1: /// member suspense debtor ledger wise
                    reportHeader = "Member Suspense Debtor Ledger-wise and Member-wiseas on " + toDateStr;
                    break;
                
            }
            DateTime.TryParse(toDateStr, out DateTime toDate);
            // Print PDF / Download Excel draw the outstanding list directly; the RDLC print below is unchanged.
            if (_output.Format is "pdf" or "xlsx" && trnType is 1 or 2 or 3)
            {
                var statement = await _reportsHandler.GetMemberReport(reportId, brCode);
                if (statement == null) return Array.Empty<byte>();
                var bank = await _generalHandler.GetSocietyData(brCode);
                var rows = await _reportsMemberHandler.GetRptMemberTrnOS(toDate.Date, trnType, brCode);
                _output.Title = statement.ReportName?.Trim();
                return MemberOutstandingExport.Write(_output.Format, trnType, bank.Bank_Name ?? "", SocietyAddress(bank), brCode,
                    toDate.Date, rows, statement.FirstSignature, statement.SecondSignature, statement.ThirdSignature);
            }
            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            var societyName = await _generalHandler.GetSocietyName(brCode);
            var parameters = new Dictionary<string, string>
            {
                { "paramSocietyName", societyName },
                { "paramReportHeader",reportHeader  }
            };
            byte[] pdfAsBytes = Array.Empty<byte>();
            using (FileStream stream = System.IO.File.OpenRead(path))
            {
                pdfAsBytes = await _reportsMemberHandler.GetMemberTrnOSToPrintAsBytes("Ds_MemberTrn",  toDate, trnType, brCode, stream, parameters);
            }
            var pdfReport = CreatePDFAsBytes(pdfAsBytes);
            return pdfReport;
        }

        [HttpGet]
        [Route("GetMemberList")]
        public async Task<byte[]> GetMemberList([FromQuery] DateTime asOnDate,[FromQuery] List<int> memberTypeList, [FromQuery] int memberStatus, [FromQuery] int reportId, [FromQuery] string brCode)
        {
            // Print PDF / Download Excel draw the list directly; the RDLC print below is unchanged.
            if (_output.Format is "pdf" or "xlsx")
            {
                var statement = await _reportsHandler.GetMemberReport(reportId, brCode);
                if (statement == null) return Array.Empty<byte>();
                var bank = await _generalHandler.GetSocietyData(brCode);
                var rows = await _reportsMemberHandler.GetMemberList(asOnDate.Date, memberTypeList, memberStatus, brCode);
                _output.Title = statement.ReportName?.Trim();
                return MemberListExport.Write(_output.Format, bank.Bank_Name ?? "", SocietyAddress(bank), brCode, asOnDate.Date, memberStatus,
                    rows, statement.FirstSignature, statement.SecondSignature, statement.ThirdSignature);
            }
            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            var societyName = await _generalHandler.GetSocietyName(brCode);
            var parameters = new Dictionary<string, string>
            {
                { "paramSocietyName", societyName },
                { "paramReportHeader","Member List as on " + asOnDate.ToString("dd-MM-yyyy")}
            };
            byte[] pdfAsBytes = Array.Empty<byte>();
            using (FileStream stream = System.IO.File.OpenRead(path))
            {
                pdfAsBytes = await _reportsMemberHandler.GetMemberListToPrintAsBytes("Ds_MemberList",asOnDate , memberTypeList,memberStatus, brCode, stream, parameters);
            }
            var pdfReport = CreatePDFAsBytes(pdfAsBytes);
            return pdfReport;
        }

        [HttpGet]
        [Route("GetVoutersList")]
        public async Task<byte[]> GetMemberVoutersList([FromQuery] DateTime asOnDate, [FromQuery] List<int> memberTypeList, [FromQuery] int memberStatus,[FromQuery] int minimumSCBalance, [FromQuery] int reportId, [FromQuery] string brCode)
        {
            // Print PDF / Download Excel draw the voters list directly (A4 landscape); the RDLC print below is unchanged.
            if (_output.Format is "pdf" or "xlsx")
            {
                var statement = await _reportsHandler.GetMemberReport(reportId, brCode);
                if (statement == null) return Array.Empty<byte>();
                var bank = await _generalHandler.GetSocietyData(brCode);
                var rows = await _reportsMemberHandler.GetMemberVoutersList(asOnDate.Date, memberTypeList, [memberStatus], minimumSCBalance, brCode);
                _output.Title = statement.ReportName?.Trim();
                return MemberVotersListExport.Write(_output.Format, bank.Bank_Name ?? "", SocietyAddress(bank), brCode, asOnDate.Date,
                    memberStatus, minimumSCBalance, rows, statement.FirstSignature, statement.SecondSignature, statement.ThirdSignature);
            }
            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            var societyName = await _generalHandler.GetSocietyName(brCode);
            var parameters = new Dictionary<string, string>
            {
                { "paramSocietyName", societyName },
                { "paramReportHeader","Member List as on " + asOnDate.ToString("dd-MM-yyyy")}
            };
            byte[] pdfAsBytes = Array.Empty<byte>();
            using (FileStream stream = System.IO.File.OpenRead(path))
            {
                pdfAsBytes = await _reportsMemberHandler.GetMemberVoutersListToPrintAsBytes("Ds_MemberList", asOnDate, memberTypeList, memberStatus, minimumSCBalance , brCode, stream, parameters);
            }
            var pdfReport = CreatePDFAsBytes(pdfAsBytes);
            return pdfReport;
        }

        /// <summary>
        /// Member register (report 11) for members numbered fromMemNo..toMemNo, one member per page. Print PDF and
        /// Download Excel use <see cref="MemberRegisterExport"/>; Print (RDLC) uses MemberRegister.rdlc (Windows hosts only).
        /// </summary>
        [HttpGet]
        [Route("GetMemberRegister")]
        public async Task<IActionResult> GetMemberRegister([FromQuery] string? fromMemNo, [FromQuery] string? toMemNo,
            [FromQuery] int reportId, [FromQuery] string brCode)
        {
            const int maxMembers = 500;
            if (string.IsNullOrWhiteSpace(fromMemNo) || string.IsNullOrWhiteSpace(toMemNo)) return BadRequest("Enter the member number range.");
            fromMemNo = fromMemNo.Trim();
            toMemNo = toMemNo.Trim();
            var rows = await _reportsMemberHandler.GetMemberRegisterAsync(fromMemNo, toMemNo, brCode);
            if (rows.Count == 0) return BadRequest($"No members numbered {fromMemNo} to {toMemNo} in this branch.");
            if (rows.Select(r => r.Mem_Id).Distinct().Count() > maxMembers) return BadRequest($"Print at most {maxMembers} members at a time.");

            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var societyName = await _generalHandler.GetSocietyName(brCode);
            if (_output.Format is "pdf" or "xlsx")
            {
                _output.Title = report.ReportName?.Trim();
                var bytes = MemberRegisterExport.Write(_output.Format, societyName, fromMemNo, toMemNo, this.GetUserInfoDto().CurrentDate,
                    rows, path => _output.ReadPhoto(path), report.FirstSignature, report.SecondSignature, report.ThirdSignature);
                return File(bytes, _output.Format == "pdf" ? "application/pdf" : Infin8.Coapp.Utility.SingleSheetWorkbook.ContentType);
            }

            // MemberRegister.rdlc binds the photo as bytes (Fields!PhotoImage); one array per member is shared by its rows.
            foreach (var member in rows.GroupBy(r => r.Mem_Id))
            {
                var photo = _output.ReadPhoto(member.First().MemberPhoto);
                foreach (var row in member) row.PhotoImage = photo;
            }
            var path = Path.Combine(_webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            var pdf = _output.Render(path, [new ReportParameter("paramSocietyName", societyName)], new ReportDataSource("Ds_MemberRegister", rows));
            return File(pdf, "application/pdf");
        }

        [HttpGet]
        [Route("GetNewMembers/{fromDateStr}/{toDateStr}/{reportId:int}/{brCode}")]
        public async Task<byte[]> GetNewMembers(string fromDateStr, string toDateStr, int trnType, int reportId, string brCode)
        {
            string reportHeader = "Admission of new members from " + fromDateStr + " to " + toDateStr;
            DateTime.TryParse(fromDateStr, out DateTime fromDate);
            DateTime.TryParse(toDateStr, out DateTime toDate);
            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            var societyName = await _generalHandler.GetSocietyName(brCode);
            var parameters = new Dictionary<string, string>
            {
                { "paramSocietyName", societyName },
                { "paramReportHeader",reportHeader  }
            };
            byte[] pdfAsBytes = Array.Empty<byte>();
            using (FileStream stream = System.IO.File.OpenRead(path))
            {
                pdfAsBytes = await _reportsMemberHandler.GetNewMembersToPrintAsBytes("Ds_MemberTrn", fromDate, toDate, brCode, stream, parameters);
            }
            var pdfReport = CreatePDFAsBytes(pdfAsBytes);
            return pdfReport;
        }

        /// <summary>
        /// Personal register for members numbered fromMemNo..toMemNo between two dates (yyyy-MM-dd): to members (report 84)
        /// or for the society (report 85, PDF and Excel only, with the loan position as on toDate).
        /// </summary>
        [HttpGet]
        [Route("GetPersonalRegister")]
        public async Task<IActionResult> GetPersonalRegister([FromQuery] string fromMemNo, [FromQuery] string toMemNo, [FromQuery] DateTime fromDate,
            [FromQuery] DateTime toDate, [FromQuery] int reportId, [FromQuery] string brCode)
        {
            if (string.IsNullOrWhiteSpace(fromMemNo) || string.IsNullOrWhiteSpace(toMemNo)) return BadRequest("Enter the member number range.");
            const int personalRegisterForSociety = 85;
            var forSociety = reportId == personalRegisterForSociety;
            // Print PDF / Download Excel draw a statement per member; the RDLC print below is unchanged.
            if (_output.Format is "pdf" or "xlsx")
            {
                const int personalRegisterGroup = 11;
                var register = await _reportsHandler.GetGroupReport(personalRegisterGroup, reportId, brCode);
                if (register == null) return BadRequest("The personal register is not set up for this branch.");
                var bank = await _generalHandler.GetSocietyData(brCode);
                var statement = forSociety
                    ? await _reportsMemberHandler.GetPersonalRegisterSocietyStatementAsync(fromMemNo.Trim(), toMemNo.Trim(), fromDate.Date, toDate.Date, brCode)
                    : await _reportsMemberHandler.GetPersonalRegisterStatementAsync(fromMemNo.Trim(), toMemNo.Trim(), fromDate.Date, toDate.Date, brCode);
                var title = register.ReportName?.Trim() is { Length: > 0 } name ? name
                    : forSociety ? "Personal Register for Society" : "Personal Register to Members";
                _output.Title = title;
                var bytes = PersonalRegisterExport.Write(_output.Format, title, bank.Bank_Name ?? "", SocietyAddress(bank), brCode, fromDate.Date, toDate.Date,
                    fromMemNo.Trim(), toMemNo.Trim(), statement, register.FirstSignature, register.SecondSignature, register.ThirdSignature, forSociety);
                return File(bytes, _output.Format == "pdf" ? "application/pdf" : Infin8.Coapp.Utility.SingleSheetWorkbook.ContentType);
            }
            // PersonalRegisterSociety.rdlc never existed, in TSIS or here.
            if (forSociety) return BadRequest("The personal register for the society prints only as PDF or Excel.");
            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            byte[] pdfAsBytes;
            using (FileStream stream = System.IO.File.OpenRead(path))
            {
                pdfAsBytes = await _reportsMemberHandler.GetPersonalRegisterToPrintAsBytes("Ds_PersonalReg", fromMemNo.Trim(), toMemNo.Trim(), fromDate, toDate, brCode, stream);
            }
            return File(pdfAsBytes, "application/pdf");
        }

        [HttpGet]
        [Route("GetMemberAddress")]
        public async Task<byte[]> GetMemberAddress([FromQuery] List<int> memberTypeList, [FromQuery] int memberStatus, [FromQuery] int reportId, [FromQuery] string brCode)
        {
            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            // MemberAddress.rdlc is an address-label sheet and declares no report parameters.
            var parameters = new Dictionary<string, string>();
            byte[] pdfAsBytes;
            using (FileStream stream = System.IO.File.OpenRead(path))
            {
                pdfAsBytes = await _reportsMemberHandler.GetMemberAddressToPrintAsBytes("DS_MemberAddress", memberTypeList, memberStatus, brCode, stream, parameters);
            }
            return CreatePDFAsBytes(pdfAsBytes);
        }

        [HttpGet]
        [Route("GetMemberCancellation/{fromDateStr}/{toDateStr}/{reportId:int}/{brCode}")]
        public async Task<byte[]> GetMemberCancellation(string fromDateStr, string toDateStr, int reportId, string brCode)
        {
            DateTime.TryParse(fromDateStr, out DateTime fromDate);
            DateTime.TryParse(toDateStr, out DateTime toDate);
            // Print PDF / Download Excel draw each cancellation with its net and how it was settled; the RDLC print below is unchanged.
            if (_output.Format is "pdf" or "xlsx")
            {
                var statement = await _reportsHandler.GetMemberReport(reportId, brCode);
                if (statement == null) return Array.Empty<byte>();
                var bank = await _generalHandler.GetSocietyData(brCode);
                var rows = await _reportsMemberHandler.GetMemberCancellationVouchersAsync(fromDate.Date, toDate.Date, brCode);
                _output.Title = statement.ReportName?.Trim();
                return MemberCancellationExport.Write(_output.Format, bank.Bank_Name ?? "", SocietyAddress(bank), brCode, fromDate.Date,
                    toDate.Date, rows, statement.FirstSignature, statement.SecondSignature, statement.ThirdSignature);
            }
            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            var parameters = new Dictionary<string, string>
            {
                { "paramSocietyName", await _generalHandler.GetSocietyName(brCode) },
                { "paramReportHeader", "Members Cancellation from " + fromDate.ToString("dd-MM-yyyy") + " to " + toDate.ToString("dd-MM-yyyy") }
            };
            byte[] pdfAsBytes;
            using (FileStream stream = System.IO.File.OpenRead(path))
            {
                pdfAsBytes = await _reportsMemberHandler.GetMemberCancellationToPrintAsBytes("Ds_MemberCancellation", fromDate, toDate, brCode, stream, parameters);
            }
            return CreatePDFAsBytes(pdfAsBytes);
        }

        [HttpGet]
        [Route("GetMemberKYC/{memId:decimal}/{reportId:int}/{brCode}")]
        public async Task<byte[]> GetMemberKYC(decimal memId, int reportId, string brCode)
        {
            var report = await _reportsHandler.GetReportNameWithSignature(reportId);
            var path = Path.Combine(this._webHostEnvironment.ContentRootPath, "Reports", _output.Layout(report.Report_Id, report.ReportName, report.ReportFileName));
            var societyName = await _generalHandler.GetSocietyName(brCode);
            //var kyc = await _reportsMemberHandler.GetMemberKYC(memId);
            var parameters = new Dictionary<string, string>
            {
                { "paramSocietyName", societyName }
            };
            byte[] pdfAsBytes = Array.Empty<byte>();
            using (FileStream stream = System.IO.File.OpenRead(path))
            {
                //pdfAsBytes = _reportsHandler.CreateLocalReport("Ds_MemberKYC", stream, kyc, parameters);
                pdfAsBytes = await _reportsMemberHandler.GetMemberKYCToPrintAsBytes("Ds_MemberKYC", memId,brCode, stream, parameters);
            }
            var pdfReport = CreatePDFAsBytes(pdfAsBytes);
            return pdfReport;
        }
        // "THIRUVATRIYUR, CHENNAI - 641000": address parts once each, then the pincode.
        internal static string? SocietyAddress(Gen_Bank_Name bank)
        {
            var parts = new[] { bank.Bank_Address, bank.Bank_Address2, bank.Bank_City }
                .Select(p => p?.Trim()).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase);
            var address = string.Join(", ", parts);
            var pincode = bank.Bank_Pincode?.Trim();
            if (!string.IsNullOrEmpty(pincode)) address = address.Length > 0 ? $"{address} - {pincode}" : pincode;
            return address.Length > 0 ? address : null;
        }

        private IActionResult CreatePDF(byte[] pdfAsBytes)
        {
            try
            {
                return File(pdfAsBytes, "application/pdf");
            }
            catch (Exception)
            {
                return File(Array.Empty<byte>(), "application/pdf");
            }
        }

        private byte[] CreatePDFAsBytes(byte[] pdfAsBytes)
        {
            try
            {
                return  File(pdfAsBytes, "application/pdf").FileContents;
            }
            catch (Exception)
            {
                return File(Array.Empty<byte>(), "application/pdf").FileContents;
            }
        }
    }
}
