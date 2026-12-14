using System.Globalization;
using System.Net.Http.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Utility.Enums;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;

namespace Infin8.Coapp.UI.Client.Pages.AccountsDashboard;

public partial class AccountTransactionExplorer
{
    [Inject] private HttpClient Http { get; set; } = default!;
    [Inject] private AuthenticationStateProvider Auth { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private enum Level { Groups, Ledgers, Months, Days, Vouchers, Voucher }
    private static readonly string[] Titles = ["Account groups", "Ledger balances", "Monthly activity", "Daily activity", "Vouchers", "Voucher detail"];
    private static readonly string[] RowLabels = ["Account group", "Ledger", "Month", "Date", "Voucher"];
    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
    private record Row(string Label, decimal Receipts, decimal Payments, decimal Opening = 0,
        decimal Closing = 0, decimal Id = 0, DateTime Date = default, string? SlipNumbers = null, string? Narration = null);

    private Level level;
    private bool busy, loaded;
    private bool canPrintDisbursement;
    private string? branch, error;
    private DateTime requestedDate, asOf, yearStart, lastDate;
    private Row group = default!, month = default!, day = default!;
    private AccountLedgerBalance ledger = default!;
    private List<AccountLedgerBalance> balances = [];
    private List<Row> daily = [], vouchers = [], rows = [];
    private PostedVoucherPrintVM? voucher;
    private string selectedVoucherNumber = "";

    private static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string DisplayDate(DateTime d) => d.ToString("dd MMM yyyy", India);
    private static string Money(decimal value) => value.ToString("N2", India);
    private decimal TotalOpening => level <= Level.Ledgers ? rows.Sum(r => r.Opening) : rows[0].Opening;
    private decimal TotalClosing => level <= Level.Ledgers ? rows.Sum(r => r.Closing) : rows[^1].Closing;

    protected override async Task OnInitializedAsync()
    {
        busy = true;
        var user = await Utilities.GetUserInfoDtoFromASP(Auth);
        canPrintDisbursement = user.SocietyType.ToInstitutionType() == InstitutionType.ECS
            && user.Roles.Any(r => r is "Admin" or "Checker");
        branch = user.BrCode;
        yearStart = user.YrBeginningDate.Date;
        lastDate = user.CurrentDate.Date < user.YrEndDate.Date ? user.CurrentDate.Date : user.YrEndDate.Date;
        requestedDate = lastDate;
        busy = false;
        await LoadBalances();
    }

    private async Task LoadBalances()
    {
        if (requestedDate < yearStart || requestedDate > lastDate || yearStart == default)
        {
            error = "Choose a date within the financial year and on or before the business date.";
            return;
        }
        await Load(async () =>
        {
            balances = await Get<List<AccountLedgerBalance>>($"ledgers?asOf={Iso(requestedDate)}");
            asOf = requestedDate;
            GoBack(Level.Groups);
            loaded = true;
        });
    }

    private async Task SelectRow(Row row)
    {
        if (busy) return;
        await Load(async () =>
        {
            switch (level)
            {
                case Level.Groups:
                    group = row;
                    GoBack(Level.Ledgers);
                    break;
                case Level.Ledgers:
                    var days = await Get<List<AccountDayMovement>>($"ledgers/{row.Id}/days?asOf={Iso(asOf)}");
                    if (!MatchesSelection(row, days.Sum(d => d.Receipts), days.Sum(d => d.Payments))) return;
                    ledger = balances.Single(l => l.LedgerId == row.Id);
                    var balance = ledger.Opening;
                    daily = [];
                    foreach (var d in days)
                    {
                        var closing = ledger.BalanceAfter(balance, d.Receipts, d.Payments);
                        daily.Add(new(DisplayDate(d.Date), d.Receipts, d.Payments, balance, closing, Date: d.Date));
                        balance = closing;
                    }
                    GoBack(Level.Months);
                    break;
                case Level.Months:
                    month = row;
                    GoBack(Level.Days);
                    break;
                case Level.Days:
                    var slips = await Get<List<AccountVoucherMovement>>($"ledgers/{ledger.LedgerId}/vouchers?day={Iso(row.Date)}");
                    if (!MatchesSelection(row, slips.Sum(v => v.Receipts), slips.Sum(v => v.Payments))) return;
                    vouchers = slips.Select(v => new Row(string.IsNullOrWhiteSpace(v.Number) ? $"Voucher {v.VoucherId}" : v.Number,
                        v.Receipts, v.Payments, Id: v.VoucherId, Narration: v.Narration,
                        SlipNumbers: string.Join(" / ", new[] { v.ReceiptNumber, v.PaymentNumber }.Where(n => !string.IsNullOrWhiteSpace(n))))).ToList();
                    day = row;
                    GoBack(Level.Vouchers);
                    break;
                case Level.Vouchers:
                    var detail = await Get<PostedVoucherPrintVM>($"vouchers/{row.Id}?day={Iso(day.Date)}");
                    var lines = detail.Transactions.Where(t => t.Led_Id == ledger.LedgerId).ToList();
                    if (!MatchesSelection(row, lines.Sum(t => (decimal)t.Voc_Rpt), lines.Sum(t => (decimal)t.Voc_Pmt))) return;
                    voucher = detail;
                    selectedVoucherNumber = row.Label;
                    level = Level.Voucher;
                    break;
            }
        });
    }

    private bool MatchesSelection(Row selected, decimal receipts, decimal payments)
    {
        if (selected.Receipts == receipts && selected.Payments == payments) return true;
        error = "The postings have changed since these balances were loaded. Select Show balances to refresh the enquiry.";
        return false;
    }

    private void GoBack(Level target)
    {
        error = null;
        level = target;
        rows = level switch
        {
            Level.Groups => balances.GroupBy(l => new { l.GroupId, l.GroupName }).Select(g =>
                new Row(g.Key.GroupName, g.Sum(l => l.Receipts), g.Sum(l => l.Payments),
                    g.Sum(l => l.Opening), g.Sum(l => l.Closing), g.Key.GroupId)).ToList(),
            Level.Ledgers => balances.Where(l => l.GroupId == group.Id).Select(l =>
                new Row(l.LedgerName, l.Receipts, l.Payments, l.Opening, l.Closing, l.LedgerId)).ToList(),
            Level.Months => daily.GroupBy(d => new DateTime(d.Date.Year, d.Date.Month, 1)).Select(g =>
                new Row(g.Key.ToString("MMMM yyyy", India), g.Sum(d => d.Receipts), g.Sum(d => d.Payments),
                    g.First().Opening, g.Last().Closing, Date: g.Key)).ToList(),
            Level.Days => daily.Where(d => d.Date.Year == month.Date.Year && d.Date.Month == month.Date.Month).ToList(),
            Level.Vouchers => vouchers,
            _ => []
        };
    }

    private IEnumerable<string> PathLabels()
    {
        if (level >= Level.Ledgers) yield return group.Label;
        if (level >= Level.Months) yield return ledger.LedgerName;
        if (level >= Level.Days) yield return month.Label;
        if (level >= Level.Vouchers) yield return day.Label;
    }

    private async Task<T> Get<T>(string path) =>
        await Http.GetFromJsonAsync<T>($"api/account-explorer/{path}") ?? throw new HttpRequestException();

    private async Task Load(Func<Task> action)
    {
        busy = true;
        error = null;
        try { await action(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { error = "Could not load the selected account records. Refresh the balances and try again."; }
        finally { busy = false; }
    }

    private async Task DownloadExcel()
    {
        var sheet = new List<SheetRow>();
        void Add(bool bold, params object?[] values) =>
            sheet.Add(new(values.Select(v => new SheetCell(v)).ToList(), Emphasis: bold));
        Add(false, "Branch", branch, "From", yearStart, "As of", asOf);
        if (level > Level.Groups) Add(false, string.Join(" › ", PathLabels()));
        if (level == Level.Voucher && voucher != null)
        {
            Add(false, "Voucher", selectedVoucherNumber, "Date", voucher.Voc_Date);
            Add(false, "Transaction ID", voucher.Voc_Id.ToString(), "Type", voucher.GetTransactionTypeName(), "Amount", voucher.Amount);
            Add(false, "Receipt no.", voucher.Voc_Rpt_No, "Payment no.", voucher.Voc_Pmt_No);
            Add(false, "Member", voucher.Member, "Narration", voucher.Voc_Narration);
            Add(true, "Ledger", "Mode", "Line narration", "Receipts", "Payments");
            foreach (var t in voucher.Transactions)
                Add(false, t.Led_Name ?? $"Ledger {t.Led_Id}", t.Voc_Trn_Type switch { 1 => "Cash", 2 => "Adjustment", _ => "—" }, t.Voc_Narr, t.Voc_Rpt, t.Voc_Pmt);
            Add(true, "Voucher totals", null, null, voucher.Transactions.Sum(t => (decimal)t.Voc_Rpt), voucher.Transactions.Sum(t => (decimal)t.Voc_Pmt));
            if (voucher.BankReferences.Any()) Add(true, "Bank", "Cheque no.", "Cheque date", "Amount");
            foreach (var bank in voucher.BankReferences) Add(false, bank.BankName, bank.ChequeNo, bank.ChequeDate, bank.Amount);
        }
        else if (level == Level.Vouchers)
        {
            Add(true, "Voucher", "Receipt / payment no.", "Narration", "Receipts", "Payments");
            foreach (var r in rows) Add(false, r.Label, r.SlipNumbers, r.Narration, r.Receipts, r.Payments);
            Add(true, "Total", null, null, rows.Sum(r => r.Receipts), rows.Sum(r => r.Payments));
        }
        else
        {
            Add(true, RowLabels[(int)level], "Opening balance", "Receipts", "Payments", "Closing balance");
            foreach (var r in rows) Add(false, level is Level.Months or Level.Days ? r.Date : r.Label, r.Opening, r.Receipts, r.Payments, r.Closing);
            if (rows.Count > 0) Add(true, "Total", TotalOpening, rows.Sum(r => r.Receipts), rows.Sum(r => r.Payments), TotalClosing);
        }
        var title = Titles[(int)level];
        var bytes = ReportWorkbook.Write([title], [2.8, 2, 3, 2, 2, 2], sheet);
        await JS.InvokeVoidAsync("saveAsFile", $"{title} {Iso(asOf)}.xlsx", bytes, SingleSheetWorkbook.ContentType);
    }

    private async Task Print() => await JS.InvokeVoidAsync("printElement", "account-explorer-report",
        $"Account Transaction Explorer · {Titles[(int)level]} · {DisplayDate(asOf)}");
}
