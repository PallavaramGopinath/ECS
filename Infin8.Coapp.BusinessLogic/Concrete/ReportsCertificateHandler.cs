using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>
    /// Certificate reports, ported from TSIS frmReportViewer.Print_Certificate* / ReportService.GetCertificateLoan.
    /// The wording is TSIS's, with its spelling corrected.
    /// </summary>
    public class ReportsCertificateHandler : IReportsCertificateHandler
    {
        public const int LoanCertificate = 117;
        public const int FDLoanCertificate = 118;
        public const int FDPaymentCertificate = 119;

        readonly IUnitOfWork _unitOfWork;
        readonly IUtilityHandler _utility;

        public ReportsCertificateHandler(IUnitOfWork unitOfWork, IUtilityHandler utility)
        {
            _unitOfWork = unitOfWork;
            _utility = utility;
        }

        public Task<List<DropdownItem>> GetMemberLoansAsync(decimal memId, string brCode) =>
            _unitOfWork.ReportsCertificate.GetMemberLoansAsync(memId, brCode);

        public async Task<CertificateReportData> BuildAsync(rptReportCertificateObject req)
        {
            string brCode = req.BrCode ?? "";
            string period = $"{req.FromDate:dd-MM-yyyy} to {req.ToDate:dd-MM-yyyy}";
            switch (req.ReportId)
            {
                case LoanCertificate:
                {
                    var c = await _unitOfWork.ReportsCertificate.GetCertificateLoanAsync(req.LoanId, req.FromDate, req.ToDate, brCode);
                    if (c == null || c.Mem_Id != req.MemId) return new CertificateReportData { Message = "Choose a loan belonging to the selected member." };
                    double total = c.PrlColl_Amt + c.IntColl_Amt;
                    if (total <= 0) return new CertificateReportData { Message = $"Nothing was paid on loan {c.Loan_No} from {period}." };
                    return new CertificateReportData
                    {
                        Rows = new[] { c },
                        Content = $"This is to certify that {c.MemberName?.Trim()} (member {c.MemberNo?.Trim()}) paid "
                                + $"Rs. {Rs(total)} ({Words(total)}) towards principal and interest on {LoanPurpose(c.Purpose)}, "
                                + $"loan {c.Loan_No?.Trim()}, from {period}."
                    };
                }
                case FDLoanCertificate:
                {
                    var rows = await _unitOfWork.ReportsCertificate.GetCertificateFDLoanAsync(req.MemId, req.FromDate, req.ToDate, brCode);
                    if (rows.Count == 0) return new CertificateReportData { Message = $"This member repaid no loan against fixed deposit from {period}." };
                    double paid = rows.Sum(r => r.PrlColl_Amt + r.IntColl_Amt);
                    return new CertificateReportData
                    {
                        DataSetName = "DS_CertificateLoan",
                        Rows = rows,
                        Content = $"This is to certify that {rows[0].MemberName?.Trim()} (member {rows[0].MemberNo?.Trim()}) "
                                + $"paid Rs. {Rs(paid)} ({Words(paid)}) towards principal and interest on loans against fixed deposits from {period}."
                    };
                }
                case FDPaymentCertificate:
                {
                    var rows = await _unitOfWork.ReportsCertificate.GetCertificateFDPaymentAsync(req.MemId, req.FromDate, req.ToDate, brCode);
                    if (rows.Count == 0) return new CertificateReportData { Message = $"This member has no fixed deposit payment from {period}." };
                    double interest = rows.Sum(r => r.InterestPaidAmount);
                    return new CertificateReportData
                    {
                        DataSetName = "DS_CertificateFDPayment",
                        Rows = rows,
                        Content = $"This is to certify that {rows[0].MemberName?.Trim()} (member {rows[0].MemberNo?.Trim()}) "
                                + $"received Rs. {Rs(interest)} ({Words(interest)}) in interest on fixed deposits from {period}."
                    };
                }
                default:
                    return new CertificateReportData { Message = $"Report {req.ReportId} is not a certificate." };
            }
        }

        private static string Rs(double amount) => amount.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("en-IN"));

        /// <summary>"SURETY" -> "SURETY Loan"; a scheme name that already ends in "loan" is used as is.</summary>
        private static string LoanPurpose(string? schemeName)
        {
            var name = (schemeName ?? "").Trim();
            if (name.Length == 0) return "the loan";
            return name.EndsWith("loan", StringComparison.OrdinalIgnoreCase) ? name : name + " Loan";
        }

        /// <summary>IUtilityHandler.RupeesInWords already returns "Rupees … only".</summary>
        private string Words(double amount) => _utility.RupeesInWords(amount).Trim();
    }
}
