namespace Infin8.Coapp.Dto;

public record MemberPortfolio(MemberDetailsVM2 Member, List<MemberDashBoardAccountsDto> Accounts,
    List<MemberDashBoardLoans> Loans, List<MemberDashBoardTD> Deposits);
