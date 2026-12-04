using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.Reporting;

// Scoped to one report action. Both exports consume the very same data supplied to the legacy print.
public sealed class ReportOutput(Microsoft.AspNetCore.Hosting.IWebHostEnvironment environment)
{
    public string? Format { get; set; }
    public string? Title { get; set; }

    public byte[] WriteTable(string[] headings, double[] widths, List<Infin8.Coapp.Utility.SheetRow> rows)
    {
        var table = new ReportTable(headings, widths, rows);
        return Format == "xlsx" ? ReportFiles.Workbook(table) : ReportFiles.Pdf(table);
    }

    public string Layout(int reportId, string? title, string? file)
    {
        Title = title?.Trim();
        if (Format == null) return file ?? "";
        return reportId switch
        {
            142 when file?.Trim() == "MemberTransaction.rdlc" => "MemberNewAdmission.rdlc",
            39 => "RecurringDepositRegister.rdlc",
            _ => file?.Trim() ?? ""
        };
    }

    public byte[] Render(string path, IEnumerable<ReportParameter> parameters, params ReportDataSource[] sources)
    {
        using var stream = File.OpenRead(path);
        if (Format != null) return Export(stream, parameters.ToDictionary(p => p.Name, p => p.Values.Cast<string>().FirstOrDefault() ?? ""), sources);
        using var report = new LocalReport { EnableExternalImages = true };
        report.LoadReportDefinition(stream);
        foreach (var source in sources) report.DataSources.Add(source);
        report.SetParameters(parameters);
        return report.Render("PDF");
    }

    public byte[] Export(Stream stream, Dictionary<string,string> parameters, params ReportDataSource[] sources)
    {
        var title = Title ?? parameters.GetValueOrDefault("paramReportHeader") ?? "Report";
        var sheet = new ReportTable(stream, title, parameters, sources.ToDictionary(s => s.Name, s => s.Value), ReadPhoto);
        return Format == "xlsx" ? ReportFiles.Workbook(sheet) : ReportFiles.Pdf(sheet);
    }

    /// <summary>A member photo's bytes from its stored /uploads/member-photos/ path (or the bytes themselves); null otherwise.</summary>
    public byte[]? ReadPhoto(object? source)
    {
        if (source is byte[] bytes) return bytes;
        if (source is not string path || string.IsNullOrWhiteSpace(path)) return null;
        const string prefix = "/uploads/member-photos/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var name = path[prefix.Length..];
        if (name.Length == 0 || name is "." or ".." || name.Contains('/') || name.Contains('\\')) return null;
        var file = environment.WebRootFileProvider.GetFileInfo("uploads/member-photos/" + name);
        if (!file.Exists || file.IsDirectory) return null;
        using var stream = file.CreateReadStream();
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }
}
