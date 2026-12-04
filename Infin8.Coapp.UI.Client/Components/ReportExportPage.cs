using System.Net.Http.Json;
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Infin8.Coapp.UI.Client.Components;

public abstract class ReportExportPage : ComponentBase
{
    [Inject] private HttpClient ReportHttp { get; set; } = default!;
    [Inject] private IJSRuntime ReportJs { get; set; } = default!;
    protected bool ExportBusy { get; private set; }
    protected string? ExportError { get; private set; }
    private string format = "";
    protected bool PortableExport => format.Length > 0;
    private bool requested;
    private string? pdfTab;

    protected async Task RunReport(string selectedFormat, Func<Task> load)
    {
        if (ExportBusy) return;
        ExportBusy = true;
        ExportError = null;
        format = selectedFormat;
        requested = false;
        try
        {
            if (format == "pdf") pdfTab = await ReportJs.InvokeAsync<string?>("reserveReportPdfTab");
            await load();
            if (!requested) ExportError = "No report was generated. Check the selected report and filters.";
        }
        catch (ReportMessageException e) { ExportError = e.Message; }
        catch (Exception) { ExportError = "The report could not be generated for this selection."; }
        finally
        {
            ExportBusy = false;
            if (pdfTab != null) await ReportJs.InvokeVoidAsync("releaseReportPdfTab", pdfTab);
            pdfTab = null;
        }
    }

    protected async Task PrintReport(string url, object? body = null)
    {
        requested = true;
        if (format.Length > 0) url += (url.Contains('?') ? "&" : "?") + "export=" + format;
        using var response = body == null ? await ReportHttp.GetAsync(url) : await ReportHttp.PostAsJsonAsync(url, body);
        if (!response.IsSuccessStatusCode)
        {
            // A controller's BadRequest("...") / UnprocessableEntity("...") text is written for the user: show it.
            // It arrives as text/plain, or as a JSON string when the client asked for JSON. JSON problem details
            // (model binding errors) and other failures keep the generic message.
            if ((int)response.StatusCode is 400 or 422)
            {
                var text = (await response.Content.ReadAsStringAsync()).Trim();
                if (text.StartsWith('"'))
                {
                    try { text = System.Text.Json.JsonSerializer.Deserialize<string>(text)?.Trim() ?? ""; }
                    catch (System.Text.Json.JsonException) { text = ""; }
                }
                else if (response.Content.Headers.ContentType?.MediaType != "text/plain") text = "";
                if (text.Length is > 0 and <= 300) throw new ReportMessageException(text);
            }
            response.EnsureSuccessStatusCode();
        }
        var bytes = response.Content.Headers.ContentType?.MediaType == "application/json"
            ? await response.Content.ReadFromJsonAsync<byte[]>() : await response.Content.ReadAsByteArrayAsync();
        if (bytes == null || bytes.Length == 0)
            throw new InvalidOperationException("Empty report.");
        if (format == "xlsx")
        {
            var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? "Report.xlsx";
            await ReportJs.InvokeVoidAsync("saveAsFile", name, bytes, SingleSheetWorkbook.ContentType);
        }
        else if (format == "pdf")
        {
            var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? "Report.pdf";
            await ReportJs.InvokeVoidAsync("showReportPdf", pdfTab, name, bytes);
        }
        else await ReportJs.InvokeVoidAsync("openPdfInNewTab", Convert.ToBase64String(bytes));
    }

    /// <summary>A reason the server gave for not producing the report, shown to the user as is.</summary>
    private sealed class ReportMessageException(string message) : Exception(message);
}
