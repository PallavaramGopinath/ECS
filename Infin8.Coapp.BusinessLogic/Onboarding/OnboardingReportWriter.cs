using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>A workbook's line on the Summary sheet. <see cref="Status"/> is NOT_STARTED, ERRORS, WARNINGS or OK.</summary>
    public sealed record OnbReportUpload(string Workbook, string Title, string? FileName, string? UploadedBy, DateTime? UploadedAt,
        string? Version, int Rows, int Errors, int Warnings, string Status);

    public sealed record OnbReportIssue(OnbIssueItem Issue, string? AcknowledgedBy, DateTime? AcknowledgedAt);

    /// <summary>
    /// The discrepancy report (spec 37 §14): Summary, Errors and Warnings. The Tally sheets come with step 7. Values are
    /// written as the issue holds them, which the validator has already masked. No database.
    /// </summary>
    public static class OnboardingReportWriter
    {
        public static string FileName(string brCode, DateTime at) => $"Onboarding-{brCode}-{at:yyyyMMdd-HHmm}.xlsx";

        public static byte[] Write(string brCode, string? societyName, DateTime cutover, DateTime generatedAt, string overallStatus,
            IReadOnlyList<OnbReportUpload> uploads, IReadOnlyList<OnbReportIssue> issues)
        {
            var summary = new List<SheetRow>
            {
                Pair("Society", societyName ?? brCode),
                Pair("Society code", brCode),
                new([new SheetCell("Cut-over date"), new SheetCell(cutover.Date, NumberFormat: "d")]),
                new([new SheetCell("Position date"), new SheetCell(cutover.Date.AddDays(-1), NumberFormat: "d")]),
                new([new SheetCell("Generated"), new SheetCell(generatedAt.ToString("dd-MM-yyyy HH:mm"))]),
                Pair("Overall status", overallStatus),
                new([new SheetCell(null)]),
                Head("Workbook", "File name", "Uploaded by", "Uploaded at", "Template version", "Rows", "Errors", "Warnings", "Status"),
            };
            foreach (var u in uploads)
                summary.Add(new SheetRow(
                [
                    new SheetCell(u.Title), new SheetCell(u.FileName), new SheetCell(u.UploadedBy),
                    new SheetCell(u.UploadedAt?.ToString("dd-MM-yyyy HH:mm")), new SheetCell(u.Version),
                    new SheetCell(u.Rows), new SheetCell(u.Errors), new SheetCell(u.Warnings), new SheetCell(u.Status)
                ]));

            string Title(string code) => OnboardingSchema.Workbook(code)?.Title ?? code;
            IEnumerable<SheetCell> IssueCells(OnbIssueItem i) =>
            [
                new SheetCell(Title(i.Workbook)), new SheetCell(i.Sheet), new SheetCell(i.ExcelRow), new SheetCell(i.Column),
                new SheetCell(i.Value), new SheetCell(i.Code), new SheetCell(i.Message), new SheetCell(i.HowToFix)
            ];
            var ordered = issues.OrderBy(i => Array.FindIndex(OnboardingSchema.Workbooks.ToArray(), w => w.Code == i.Issue.Workbook))
                .ThenBy(i => i.Issue.Sheet).ThenBy(i => i.Issue.ExcelRow ?? 0).ToList();

            var errors = new List<SheetRow> { Head("Workbook", "Sheet", "Excel Row", "Column", "Value", "Issue Code", "Message", "How to Fix") };
            errors.AddRange(ordered.Where(i => i.Issue.Severity == 'E').Select(i => new SheetRow(IssueCells(i.Issue).ToList())));
            var warnings = new List<SheetRow>
                { Head("Workbook", "Sheet", "Excel Row", "Column", "Value", "Issue Code", "Message", "How to Fix", "Acknowledged By", "Acknowledged At") };
            warnings.AddRange(ordered.Where(i => i.Issue.Severity == 'W').Select(i => new SheetRow(IssueCells(i.Issue)
                .Append(new SheetCell(i.AcknowledgedBy)).Append(new SheetCell(i.AcknowledgedAt?.ToString("dd-MM-yyyy HH:mm"))).ToList())));

            double[] issueWidths = [1.0, 0.5, 0.6, 1.4, 1.4, 1.0, 5.0, 3.5];
            return ReportWorkbook.Write(
            [
                new ReportSheet("Summary", ["Onboarding discrepancy report"], [1.4, 1.6, 1.2, 1.1, 1.0, 0.6, 0.6, 0.7, 1.0], summary),
                new ReportSheet("Errors", [], issueWidths, errors) { FrozenRows = 1 },
                new ReportSheet("Warnings", [], [.. issueWidths, 1.2, 1.1], warnings) { FrozenRows = 1 },
            ]);
        }

        static SheetRow Pair(string label, string? value) => new([new SheetCell(label), new SheetCell(value)]);
        static SheetRow Head(params string[] headers) => new(headers.Select(h => new SheetCell(h)).ToList(), Header: true);
    }
}
