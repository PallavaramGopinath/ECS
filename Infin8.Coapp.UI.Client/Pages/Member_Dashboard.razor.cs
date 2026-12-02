using System.Net.Http.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;

namespace Infin8.Coapp.UI.Client.Pages;

public partial class Member_Dashboard
{
    [Inject] private HttpClient Http { get; set; } = default!;
    [Inject] private AuthenticationStateProvider Auth { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private enum Detail { Summary, Account, Loan, Deposit }
    private Detail detail;
    private DateTime from, to;
    private string branch = "";
    private string? error;
    private bool busy = true, fullHistory;
    private MemberPortfolio? portfolio;
    private SanctionMemberMatch? selected;
    private MemberDashBoardAccountsDto? account;
    private MemberDashBoardTD? deposit;
    private List<MemberLedgerVM> accountRows = [];
    private LoanLedgerVM? loanLedger;
    private TDLedgerVM? depositLedger;

    private string PeriodPath => FormattableString.Invariant($"{from:yyyy-MM-dd}/{to:yyyy-MM-dd}");
    private string Title => detail switch
    {
        Detail.Account when fullHistory => RegisterName(account!.Trn_Type),
        Detail.Account => $"{account!.Led_Name} transaction schedule",
        Detail.Loan => $"Loan ledger · {loanLedger?.Header?.LoanNo}",
        Detail.Deposit => $"{(deposit?.SchemeType == "R" ? "Recurring" : "Fixed")} deposit register · {deposit?.TD_No}",
        _ => "Member portfolio summary"
    };
    private string PrintLabel => detail == Detail.Summary ? "portfolio summary" :
        fullHistory || detail == Detail.Deposit ? "register" : detail == Detail.Account ? "schedule" : "loan ledger";
    private string PaperClass => detail == Detail.Deposit ? "deposit-paper" : detail == Detail.Summary ? "summary-paper" : "ledger-paper";
    private static string RegisterName(byte type) => type == 3 ? "Share capital register" : "Savings bank register";

    protected override async Task OnInitializedAsync()
    {
        var user = await Utilities.GetUserInfoDtoFromASP(Auth);
        branch = user.BrCode ?? "";
        from = user.YrBeginningDate.Date;
        to = user.CurrentDate.Date;
        busy = false;
    }

    private void ShowSummary()
    {
        detail = Detail.Summary;
        fullHistory = false;
        error = null;
    }

    private void ClearReport()
    {
        portfolio = null;
        ShowSummary();
    }

    private void ChangeMember()
    {
        selected = null;
        ClearReport();
    }

    private Task SelectMember(SanctionMemberMatch member)
    {
        selected = member;
        return LoadPortfolio();
    }

    private async Task LoadPortfolio()
    {
        if (busy || selected == null) return;
        ClearReport();
        if (from == default || to == default || from > to)
        {
            error = "Enter a date range with the start date on or before the end date.";
            return;
        }
        await Load(async () => portfolio = await Read<MemberPortfolio>($"portfolio/{selected.MemId}/{PeriodPath}"));
    }

    private Task OpenAccount(MemberDashBoardAccountsDto row, bool complete = false) => Load(async () =>
    {
        var path = complete ? $"register/{selected!.MemId}/{row.Trn_Type}"
            : $"dashboard-accounts-ledger/{selected!.MemId}/{row.Trn_Type}/{PeriodPath}/{branch}";
        accountRows = await Read<List<MemberLedgerVM>>(path);
        account = row;
        detail = Detail.Account;
        fullHistory = complete;
    });

    private Task OpenLoan(MemberDashBoardLoans row) => Load(async () =>
    {
        loanLedger = await Read<LoanLedgerVM>($"dashboard-loan-ledger/{row.Loan_Id}/{PeriodPath}/{branch}");
        detail = Detail.Loan;
    });

    private Task OpenDeposit(MemberDashBoardTD row) => Load(async () =>
    {
        depositLedger = await Read<TDLedgerVM>($"dashboard-td-ledger/{row.TD_Id}/{PeriodPath}/{branch}");
        deposit = row;
        detail = Detail.Deposit;
    });

    private async Task<T> Read<T>(string path) =>
        await Http.GetFromJsonAsync<T>($"api/dashboard/{path}") ?? throw new HttpRequestException();

    private async Task Load(Func<Task> request)
    {
        if (busy) return;
        busy = true;
        error = null;
        try { await request(); }
        catch (HttpRequestException) { error = "Could not load the selected member records. Please retry."; }
        catch (TaskCanceledException) { error = "The request timed out. Please retry."; }
        finally { busy = false; }
    }

    private async Task Print() => await JS.InvokeVoidAsync("printElement", "member-portfolio-report", Title);
}
