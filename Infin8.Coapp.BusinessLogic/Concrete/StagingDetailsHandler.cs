using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class StagingDetailsHandler : IStagingDetailsHandler
    {
        readonly IUnitOfWork _unitOfWork;
        readonly MemberDepositPaymentHandler _settlements;
        readonly EcsDepositInterestHandler _interest;
        public StagingDetailsHandler(EcsDepositInterestHandler interest, IUnitOfWork unitOfWork, MemberDepositPaymentHandler settlements)
        {
            _interest = interest;
            _unitOfWork = unitOfWork;
            _settlements = settlements;
        }

        private const int BankAccountId = 11;

        /// <summary>
        /// A bank receipt credits the society's own bank account, so its issue bank is that ledger's name whatever the page
        /// sent (specs/ecs-extension/45 §3). Approval reads the JSON and a member cancellation reads the column: set both.
        /// </summary>
        internal static async Task ApplySocietyBankAsync(IUnitOfWork work, DtoStaging_Details line, string branch)
        {
            if (line.Related_Account_Id != BankAccountId || line.Receipt_Amount <= 0) return;
            var ledger = (await work.TransactionsRepository.GetBankLedgerItems(branch))
                .FirstOrDefault(l => l.Value == line.Ledger_Id.ToString())
                ?? throw new EcsRecoveryException("Choose a bank ledger of this branch.");
            line.Issue_Bank_Name = ledger.Text?.Trim();
            if (string.IsNullOrWhiteSpace(line.Related_Account_Data)) return;
            var data = JsonbObject.ConvertFromJsonForOtherRelatedData(line.Related_Account_Data);
            data.Issue_Bank_Name = line.Issue_Bank_Name;
            line.Related_Account_Data = System.Text.Json.JsonSerializer.Serialize(data);
        }

        public async Task<bool> AddStagingDetails(DtoStaging_Details dtostagingDetails, UserInfoDto user)
        {
            if (dtostagingDetails.Related_Account_Id == BankAccountId && dtostagingDetails.Transaction_Type?.Trim() == MemberTransaction
                && !string.IsNullOrWhiteSpace(user.BrCode) && await _interest.IsEcs(user.BrCode))
                await ApplySocietyBankAsync(_unitOfWork, dtostagingDetails, user.BrCode);
            if (dtostagingDetails.Related_Account_Id is 7 or 8 or 9)
            {
                if (string.IsNullOrWhiteSpace(user.BrCode) || user.BrCode != dtostagingDetails.BrCode)
                    throw new EcsRecoveryException("Invalid branch.");
                if (await _interest.IsEcs(user.BrCode))
                {
                    _unitOfWork.BeginTransaction();
                    try
                    {
                        await _unitOfWork.FinalDemand.LockWriterAsync(user.BrCode,dtostagingDetails.Created_Date,user.YrId);
                        if (await _unitOfWork.MemberDepositPayment.HasPendingCancellationAsync(dtostagingDetails.Member_Id, user.BrCode))
                            throw new EcsRecoveryException(EcsLoanRecoveryHandler.PendingCancellation);
                        await _interest.CheckAsync(dtostagingDetails.Related_Account_Id, dtostagingDetails.Related_Account_Data!,
                            dtostagingDetails.Member_Id, dtostagingDetails.Created_Date, user.BrCode, 0, dtostagingDetails.CashPayment_Amount);
                        var added = await SaveDetailsAsync(dtostagingDetails, user);
                        if (added) _unitOfWork.CommitTransaction();
                        else _unitOfWork.RollBack();
                        return added;
                    }
                    catch
                    {
                        _unitOfWork.RollBack();
                        throw;
                    }
                }
            }
            return await SaveDetailsAsync(dtostagingDetails, user);
        }

        private async Task<bool> SaveDetailsAsync(DtoStaging_Details dtostagingDetails, UserInfoDto user)
        {
            if (dtostagingDetails.Related_Account_Id == EcsLoanRecoveryRepository.RecoveryAccountId)
            {
                if (string.IsNullOrWhiteSpace(user.BrCode) || dtostagingDetails.BrCode != user.BrCode)
                    throw new EcsRecoveryException("Reload the member in the current branch before initiating recovery.");
                if (await _unitOfWork.MemberDepositPayment.HasPendingCancellationAsync(dtostagingDetails.Member_Id, user.BrCode))
                    throw new EcsRecoveryException(EcsLoanRecoveryHandler.PendingCancellation);
            }

            //string accountType = "";
            decimal stagingId = 0;
            string stagingStatus = "";
            if (dtostagingDetails.Related_Account_Id == 55)
                stagingStatus = "M";
            else stagingStatus = "I";

            Staging_Details stagingDetails = new()
                {
                    Id = dtostagingDetails.Id,
                    Staging_Id = dtostagingDetails.Id,
                    Member_Id = dtostagingDetails.Member_Id,
                    Ledger_Id = dtostagingDetails.Ledger_Id,
                    Related_Account_Id = dtostagingDetails.Related_Account_Id,
                    Receipt_Amount = dtostagingDetails.Receipt_Amount,
                    Payment_Amount = dtostagingDetails.Payment_Amount,
                    Module_Name = dtostagingDetails.Module_Name,
                    Cash_Or_Adjustment = dtostagingDetails.Cash_Or_Adjustment,
                    Related_Account_Data = dtostagingDetails.Related_Account_Data,
                    Created_By = dtostagingDetails.Created_By,
                    Created_Date = dtostagingDetails.Created_Date,
                    Checked_By = dtostagingDetails.Checked_By,
                    Checked_Date = dtostagingDetails.Checked_Date,
                    Staging_Status = dtostagingDetails.Staging_Status,
                    BrCode = dtostagingDetails.BrCode,
                    Cheque_No = dtostagingDetails.Cheque_No,
                    Cheque_Date = dtostagingDetails.Cheque_Date,
                    Issue_Bank_Name = dtostagingDetails.Issue_Bank_Name,
                    Voc_Id = dtostagingDetails.Voc_Id,
                    CashReceipt_Amount = dtostagingDetails.CashReceipt_Amount,
                    CashPayment_Amount = dtostagingDetails.CashPayment_Amount,
                    AdjustmentReceipt_Amount = dtostagingDetails.AdjustmentReceipt_Amount,
                    AdjustmentPayment_Amount = dtostagingDetails.AdjustmentPayment_Amount,
                    Security_Type = dtostagingDetails.Security_Type,
                    Narration = dtostagingDetails.Transaction_Type?.Trim() == MemberTransaction ? NarrationText(dtostagingDetails.Narration) : null,
                };

            stagingId=await _unitOfWork.FinalDemand.DraftAsync(dtostagingDetails.BrCode!,dtostagingDetails.Created_By,
                dtostagingDetails.Member_Id,stagingStatus,dtostagingDetails.Created_Date);
            bool isStagingCreated=stagingId!=0;
            if (isStagingCreated && !string.IsNullOrWhiteSpace(stagingDetails.BrCode) &&
                await _unitOfWork.MemberDepositPayment.IsSettlementAsync(stagingId, stagingDetails.BrCode))
            {
                // Product components submit through AddStaging. Append to the same locked draft as ledger entries.
                var admin = user.Roles.Contains("Admin");
                if (user.BrCode != stagingDetails.BrCode || (!admin && !user.Roles.Contains("Maker")))
                    return false;
                await _settlements.EditAdjustmentAsync(stagingId, user.BrCode, user.UserId, admin,
                    stagingDetails.Related_Account_Id, stagingDetails.Ledger_Id, dtostagingDetails);
                return true;
            }

            if (string.IsNullOrEmpty(user.BrCode) || user.BrCode!=stagingDetails.BrCode)
                throw new EcsRecoveryException("Check the staging branch.");
            return await _unitOfWork.FinalDemand.StageWriteAsync(user.BrCode,stagingDetails.Created_Date,async () =>
            {
                var current=await _unitOfWork.FinalDemand.DraftAsync(user.BrCode,stagingDetails.Created_By,
                    stagingDetails.Member_Id,stagingStatus,stagingDetails.Created_Date);
                if (current!=stagingId) throw new EcsRecoveryException("The draft changed. Reload before editing.");
                if (current==0)
                    current=await _unitOfWork.StagingMaster.AddStagingMaster(new Staging_Master
                    {
                        Session_Id="", Member_Id=stagingDetails.Member_Id, Created_By=stagingDetails.Created_By,
                        Created_Date=stagingDetails.Created_Date, Staging_Status=stagingStatus,
                        BrCode=user.BrCode, Type=dtostagingDetails.Transaction_Type
                    });
                return await _unitOfWork.StagingDetails.AddStagingDetails(stagingDetails,current);
            });
        }

        public async Task<bool> AddStagingForAccountTransaction(List<Staging_Details> stagingDetails)
        {
           
            //string accountType = "";
            decimal stagingId = 0;
            string status = stagingDetails[0].Staging_Status!.Trim();
            
            Staging_Master master = new()
                {
                    Staging_Id = 0,
                    Session_Id = "",
                    Member_Id = 0,
                    Created_By = stagingDetails[0].Created_By,
                    Created_Date = stagingDetails[0].Created_Date,
                    Checked_By = 0,
                    Checked_Date = null,
                    Staging_Status = status,
                    BrCode = stagingDetails[0].BrCode,
                    Type = stagingDetails[0].Module_Name,
                    Voc_Id = 0
                };
            if (stagingDetails.Any(d=>d.BrCode!=master.BrCode || d.Created_Date.Date!=master.Created_Date.Date))
                throw new EcsRecoveryException("Inconsistent branch or date.");
            return await _unitOfWork.FinalDemand.StageWriteAsync(master.BrCode!,master.Created_Date,async () =>
            {
                stagingId=await _unitOfWork.StagingMaster.AddStagingMaster(master);
                return await _unitOfWork.StagingDetails.AddStagingDetailsForAccountTransaciton(stagingDetails,stagingId);
            });
        }
        
        public async Task<bool> DeleteStagingDetailsByStagingId(decimal stagingId, int relateAccountId, decimal ledgerId, string brCode)
        {
            bool result = false;
            try
            {
                _unitOfWork.BeginTransaction();
                await _unitOfWork.FinalDemand.LockStagingAsync(stagingId,"I",brCode,withdraw:true);
                result = await _unitOfWork.StagingDetails.DeleteStagingDetailsByStagingId(stagingId, relateAccountId,ledgerId, brCode );
                int count = await VerifyStagingIdExistinsInStagingDetails(stagingId);
                if (count == 0) 
                { 
                    result = await  _unitOfWork.StagingMaster.DeleteStagingMaster(stagingId,brCode);
                }
                _unitOfWork.Complete();
                _unitOfWork.CommitTransaction();
            }
            catch (Exception)
            {
                result = false;
                _unitOfWork.RollBack();
            }
            return result;
        }
        public async Task<bool> DeleteStagingDetails(List<Staging_Details> detailsList)
        {
            return await _unitOfWork.StagingDetails.DeleteStagingDetails(detailsList);
        }
        public async Task<int> VerifyStagingIdExistinsInStagingDetails(decimal stagingId)
        {
            return await _unitOfWork.StagingDetails.VerifyStagingIdExistinsInStagingDetails(stagingId);
        }
        public async Task<List<AccountTransactionVM>> GetAccountTransactions( DateTime createdDate, decimal memId, string stagingStatus, string brCode)
        {
            return WithDefaultNarrations(await _unitOfWork.StagingDetails.GetAccountTransactions( createdDate,memId, stagingStatus, brCode));
        }
        public async Task<List<AccountTransactionVM>> GetChekerDashboardById(decimal stagingId)
        {
            return WithDefaultNarrations(await _unitOfWork.StagingDetails.GetChekerDashboardById(stagingId));
        }

        private const string MemberTransaction = "Member Transaction";

        // What approval will write when the Maker changes nothing. Loan, RD and FD numbers are added at approval.
        private static List<AccountTransactionVM> WithDefaultNarrations(List<AccountTransactionVM> lines)
        {
            foreach (var line in lines.Where(l => l.Transaction_Type?.Trim() == MemberTransaction
                                                  && l.AccountId != MemberDepositPaymentVM.AccountId))
            {
                // Entries added to a member cancellation carry the bare cheque number.
                var inCancellation = lines.Any(l => l.Staging_Id == line.Staging_Id && l.AccountId == MemberDepositPaymentVM.AccountId);
                var cheque = string.IsNullOrWhiteSpace(line.ChequeNo) ? null
                    : inCancellation ? line.ChequeNo : "Cheque No " + line.ChequeNo.Trim();
                line.Default_Narration = new MemberVoucherNarration(line.Member_No, line.PerNo, line.Member_Name).Format(cheque);
            }
            return lines;
        }

        /// <summary>The Maker's narration on one line of text, or null when blank, which means the default.</summary>
        internal static string? NarrationText(string? narration)
        {
            var text = string.Join(' ', (narration ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (text.EnumerateRunes().Count() > StagingNarrationVM.MaxLength)
                throw new EcsRecoveryException($"Enter a narration of at most {StagingNarrationVM.MaxLength} characters.");
            return text.Length == 0 ? null : text;
        }

        public async Task SaveNarrationAsync(StagingNarrationVM line, UserInfoDto user)
        {
            if (string.IsNullOrWhiteSpace(user.BrCode)) throw new EcsRecoveryException("Invalid branch.");
            var text = NarrationText(line.Narration);
            _unitOfWork.BeginTransaction();
            try
            {
                await _unitOfWork.FinalDemand.LockStagingAsync(line.Staging_Id, "I", user.BrCode);
                var (master, rows) = await _unitOfWork.StagingDetails.GetDraftAsync(line.Staging_Id, user.BrCode);
                var row = rows.SingleOrDefault(r => r.Id == line.Detail_Id);
                if (master?.Type?.Trim() != MemberTransaction || row == null)
                    throw new EcsRecoveryException("This transaction can no longer be changed. Reload the member.");
                if (master.Created_By != user.UserId && !user.Roles.Contains("Admin"))
                    throw new EcsRecoveryException("Only the user who initiated this transaction can change its narration.");
                if (row.Related_Account_Id == MemberDepositPaymentVM.AccountId)
                    throw new EcsRecoveryException("The cancellation line has its own narration for each ledger.");
                row.Narration = text;
                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
            }
            catch
            {
                _unitOfWork.RollBack();
                throw;
            }
        }
        public async Task<List<DtoCheckerDashboard>> GetCheckerDashboard(DateTime createdDate,  string stagingStatus, string brCode)
        {
            return await _unitOfWork.StagingDetails.GetCheckerDashboard(createdDate, stagingStatus, brCode);
        }
        public async Task<string> GetAccountType(int accId)
        {
            return await _unitOfWork.StagingDetails.GetAccountType(accId);
        }
        //public async Task<string> GetAccountType(decimal createdBy, decimal memId, string stagingStatus, DateTime createdDate, string brCode)
        //{
        //    return await _unitOfWork.StagingDetails.GetAccountType(createdBy, memId, stagingStatus, createdDate, brCode);
        //}

        public async Task<Staging_Details> GetStagingDetailsById(decimal stagingId, int relatedAccountId)
        {
            return await _unitOfWork.StagingDetails.GetStagingDetailsById(stagingId,relatedAccountId);
        }

        public async Task<List<DtoAccountTransactionRelatedData>> GetStagingDetailsListById(decimal stagingId)
        {
            List<DtoAccountTransactionRelatedData> accRelatedDataList = new();
            DtoAccountTransactionRelatedData accRelatedData = new();
            var result =  await _unitOfWork.StagingDetails.GetStagingDetailsListById(stagingId);
            if (result != null && result.Any()) accRelatedDataList = result.ToList();
            return accRelatedDataList;
        }
        public Task<List<Staging_Details>> GetAllStagingDetails(decimal createdBy, decimal memId, string stagingStatus, DateTime createdDate)
        {
            throw new NotImplementedException();
        }

        public async Task<List<Staging_Details>> GetStagingDetailsByDate(DateTime stagingDate, string brCode)
        {
            return await _unitOfWork.StagingDetails.GetStagingDetailsByDate(stagingDate, brCode);
        }
        public async Task<int> IsAlreadyTransactedButNotVerifiedOrRejected(decimal memId, string transactedDate, int relatedAccountId, decimal ledgerId)
        {
            return await _unitOfWork.StagingDetails.IsAlreadyTransactedButNotVerifiedOrRejected (memId, transactedDate, relatedAccountId,ledgerId);
        }
        public async Task<bool> MakeStagingDetails(decimal stagingId, string branch)
        {
            _unitOfWork.BeginTransaction();
            try
            {
                await _unitOfWork.FinalDemand.LockStagingAsync(stagingId,"I",branch);
                var (master, rows) = await _unitOfWork.StagingDetails.GetDraftAsync(stagingId, branch);
                if (master == null || rows.Count == 0
                    || rows.Any(r => r.Related_Account_Id == MemberDepositPaymentVM.AccountId))
                {
                    _unitOfWork.RollBack();
                    return false;
                }
                if (master.Type?.Trim() == "Member Transaction" && rows.All(r => r.Cash_Or_Adjustment == 2)
                    && rows.Sum(r => (decimal)r.Receipt_Amount) != rows.Sum(r => (decimal)r.Payment_Amount))
                    throw new EcsRecoveryException("Adjustment receipts and payments must tally before submission.");

                foreach (var row in rows) row.Staging_Status = "M";
                master.Staging_Status = "M";
                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
                return true;
            }
            catch
            {
                _unitOfWork.RollBack();
                throw;
            }
        }

        public async Task<bool> CheckerStateStaging(decimal stagingId, decimal vocId, decimal checkerBy, string stagingStatus)
        {
            bool result = false;
            try
            {
                _unitOfWork.BeginTransaction();
                await _unitOfWork.FinalDemand.LockStagingAsync(stagingId,"M");
                var resultDetails = await _unitOfWork.StagingMaster.CheckerStateStaging(stagingId, vocId,checkerBy,stagingStatus );
                var resultMaster = await _unitOfWork.StagingDetails.CheckerStateStaging(stagingId,vocId, checkerBy,stagingStatus );

                if (resultDetails && resultMaster)
                {
                    _unitOfWork.Complete();
                    result = true;
                }
                else
                {
                    _unitOfWork.RollBack();
                    result = false;
                }
                _unitOfWork.CommitTransaction();
            }
            catch (Exception)
            {
                _unitOfWork.RollBack();
                result = false;
            }
            return result;
        }

        public async Task<bool> VerifyForFixedDepositLoanRecovery(int accountId, decimal memId, DateTime createdDate)
        {
            return await _unitOfWork.StagingDetails.VerifyForFixedDepositLoanRecovery(accountId, memId,createdDate);
        }

        
    }
}
