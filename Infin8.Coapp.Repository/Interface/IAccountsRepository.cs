using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public interface IAccountsRepository
    {
        Task<List<StatementLedgerBalance>> StatementLedgers(string branch, decimal year, DateTime start, DateTime through, bool profitAndLossOnly = false);
        Task<List<AccountLedgerBalance>> ExplorerLedgers(string branch, decimal year, DateTime start, DateTime through);
        Task<List<AccountDayMovement>> ExplorerDays(string branch, decimal year, DateTime start, DateTime through, decimal ledgerId);
        Task<List<AccountVoucherMovement>> ExplorerVouchers(string branch, decimal year, DateTime start, DateTime through, decimal ledgerId);
        Task<PostedVoucherPrintVM?> ExplorerVoucher(string branch, decimal year, DateTime start, DateTime through, decimal voucherId, bool forPrint = false);

        Task<bool> AddAccountsTransaction(Account_Transactions accountTransaction);
        Task<bool> EditAccountsTransaction(Account_Transactions accountTransaction);
        Task<string> GetTransactedAccountNameFromAccount_Transactions(int accId);
        #region general
        Task<decimal> GetCashLedgerId(string brCode);
        Task<bool> IsBankLedger(decimal ledgerId, string brCode);
        Task<HashSet<decimal>> GetBankLedgerIds(List<decimal> ledgerIds, string brCode);
        #endregion

        Task<(double OBAmount, double CBAmount)> GetLedgerOBAndCBAmount(decimal ledId, decimal yrId, DateTime toDate,string brCode);
        Task<double> GetPreviousReceipt(decimal ledId, decimal yrId, DateTime dateUpto, string brCode);
        Task<double> GetPreviousPayment(decimal ledId, decimal yrId, DateTime dateUpto, string brCode);
        Task<double> GetLedgerBalance(decimal ledId, decimal yrId, DateTime upToDate,string brCode);
        Task<DtoLedgerBalance> GetLedgerBalanceWithFnlId(decimal ledId, decimal yrId, DateTime upToDate, string brCode);
        Task<double> GetCashBalanceAsOnDate(decimal yrId, DateTime asOnDate, string brCode);
        string GetLedgerNameByLedId(decimal ledId);
        Task<bool> UpdateLedgerBalance(decimal yrId, DateTime fromDate, DateTime toDate,string brCode);
        Task<Fin_Yr_Master> CreateNewFinancialYear(decimal existingYrId, DateTime fromDate, DateTime toDate, decimal created_By, string brCode);
    }
}
