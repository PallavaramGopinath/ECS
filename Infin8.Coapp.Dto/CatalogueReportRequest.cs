namespace Infin8.Coapp.Dto;

public sealed class CatalogueReportRequest
{
    public int ReportId { get; set; }
    public int LoanType { get; set; }
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public decimal SelectionId { get; set; }
    public List<decimal> LoanIds { get; set; } = [];
    public List<ReimbursementPay> Applicants { get; set; } = [];
}

public sealed class ReimbursementPay
{
    public string MemberNo { get; set; } = "";
    public double GrossPay { get; set; }
    public double NetPay { get; set; }
}

public sealed record MemberJewelBalance(string? MemberNo, string? PersonalNo, string? MemberName, decimal Principal);

public sealed record PendingMemberAmount(string? MemberNo, string? MemberName, string Period, double Dividend, double Interest);
