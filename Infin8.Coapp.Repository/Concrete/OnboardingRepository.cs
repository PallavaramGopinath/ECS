using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infin8.Coapp.Repository
{
    /// <summary>
    /// ECS society onboarding (spec 37): the gate flag, the staging tables (onb_*) and the template society's masters.
    /// The gate flag gen_bank_name.is_onboarding_complete is deliberately not mapped on
    /// <see cref="Gen_Bank_Name"/>: every GetSocietyData call would then fail on a database where 37-onboarding.sql has not
    /// been run. It is read here with plain SQL instead, and a missing column counts as "complete".
    /// </summary>
    public class OnboardingRepository : Repository<Gen_Bank_Name>, IOnboardingRepository
    {
        /// <summary>Postgres "undefined_column": the database has not had 37-onboarding.sql yet.</summary>
        const string UndefinedColumn = "42703";

        /// <summary>
        /// After a missing column is seen, skip the query for this long, so a database without the column does not raise
        /// (and log) an error on every request. Running the script is picked up within this time, without a restart.
        /// </summary>
        static readonly TimeSpan MissingColumnRecheck = TimeSpan.FromMinutes(5);
        static DateTime _skipUntilUtc = DateTime.MinValue;

        public CSISContext CSISContext => (CSISContext)Context;

        public OnboardingRepository(DbContext context) : base(context)
        {
        }

        public async Task<bool> IsOnboardingCompleteAsync(string? brCode)
        {
            if (string.IsNullOrWhiteSpace(brCode) || DateTime.UtcNow < _skipUntilUtc) return true;

            var database = CSISContext.Database;
            await database.OpenConnectionAsync();
            try
            {
                await using var command = database.GetDbConnection().CreateCommand();
                // bool_and: gated if any row of the branch says false; null (no row) counts as complete.
                command.CommandText = "select bool_and(is_onboarding_complete) from gen_bank_name where brcode = @brcode";
                command.Parameters.Add(new NpgsqlParameter("@brcode", brCode));
                var value = await command.ExecuteScalarAsync();
                return value is not bool complete || complete;
            }
            catch (PostgresException ex) when (ex.SqlState == UndefinedColumn)
            {
                _skipUntilUtc = DateTime.UtcNow + MissingColumnRecheck;
                return true;
            }
            finally
            {
                await database.CloseConnectionAsync();
            }
        }

        // ================================================================ staging (§15.1)

        public Task<Onb_Session?> GetSessionAsync(string brCode) =>
            CSISContext.Onb_Session.FirstOrDefaultAsync(x => x.BrCode == brCode);

        public async Task<DateTime?> GetYearStartAsync(string brCode, decimal yrId) =>
            await CSISContext.Fin_Yr_Master.Where(x => x.BrCode == brCode && x.Yr_Id == yrId)
                .Select(x => x.From_Date).FirstOrDefaultAsync();

        public async Task<Onb_Session> AddSessionAsync(string brCode, decimal yrId, DateTime cutover, decimal usrId, DateTime now)
        {
            var max = await CSISContext.Onb_Session.Where(x => x.BrCode == brCode).MaxAsync(x => (decimal?)x.Onb_Id);
            var session = new Onb_Session
            {
                Onb_Id = BranchScopedId.Next(brCode, max),
                BrCode = brCode,
                Cutover_Date = cutover.Date,
                Position_Date = cutover.Date.AddDays(-1),
                Yr_Id = yrId,
                Status = "INVITED",
                Created_By = usrId,
                Created_At = now
            };
            CSISContext.Onb_Session.Add(session);
            return session;
        }

        public Task<List<Onb_Upload>> GetCurrentUploadsAsync(string brCode, decimal onbId) =>
            // Without the file: it can be 10 MB a workbook and is needed only for "Download my upload".
            CSISContext.Onb_Upload.AsNoTracking()
                .Where(x => x.BrCode == brCode && x.Onb_Id == onbId && x.Is_Current)
                .Select(x => new Onb_Upload
                {
                    Upload_Id = x.Upload_Id, Onb_Id = x.Onb_Id, BrCode = x.BrCode, Workbook = x.Workbook,
                    Template_Version = x.Template_Version, File_Name = x.File_Name, File_Sha256 = x.File_Sha256,
                    Sheet_Columns = x.Sheet_Columns, Uploaded_By = x.Uploaded_By, Uploaded_At = x.Uploaded_At,
                    Row_Count = x.Row_Count, Error_Count = x.Error_Count, Warning_Count = x.Warning_Count, Is_Current = x.Is_Current
                })
                .ToListAsync();

        public Task<Onb_Upload?> GetCurrentUploadFileAsync(string brCode, decimal onbId, string workbook) =>
            CSISContext.Onb_Upload.AsNoTracking()
                .Where(x => x.BrCode == brCode && x.Onb_Id == onbId && x.Workbook == workbook && x.Is_Current)
                .OrderByDescending(x => x.Upload_Id).FirstOrDefaultAsync();

        public Task<List<Onb_Row>> GetRowsAsync(string brCode, IReadOnlyCollection<decimal> uploadIds) =>
            CSISContext.Onb_Row.AsNoTracking()
                .Where(x => x.BrCode == brCode && uploadIds.Contains(x.Upload_Id))
                .OrderBy(x => x.Upload_Id).ThenBy(x => x.Sheet).ThenBy(x => x.Excel_Row)
                .ToListAsync();

        public async Task<Onb_Upload> AddUploadAsync(Onb_Upload upload, IReadOnlyList<Onb_Row> rows)
        {
            var brCode = upload.BrCode!;
            // The previous upload of this workbook stays for audit, without its staged rows.
            var previous = await CSISContext.Onb_Upload
                .Where(x => x.BrCode == brCode && x.Onb_Id == upload.Onb_Id && x.Workbook == upload.Workbook && x.Is_Current)
                .Select(x => x.Upload_Id).ToListAsync();
            if (previous.Count > 0)
            {
                await CSISContext.Onb_Row.Where(x => x.BrCode == brCode && previous.Contains(x.Upload_Id)).ExecuteDeleteAsync();
                await CSISContext.Onb_Upload.Where(x => x.BrCode == brCode && previous.Contains(x.Upload_Id))
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.Is_Current, false));
            }
            var max = await CSISContext.Onb_Upload.Where(x => x.BrCode == brCode).MaxAsync(x => (decimal?)x.Upload_Id);
            upload.Upload_Id = BranchScopedId.Next(brCode, max);
            upload.Is_Current = true;
            CSISContext.Onb_Upload.Add(upload);
            foreach (var row in rows)
            {
                row.Upload_Id = upload.Upload_Id;
                row.BrCode = brCode;
            }
            CSISContext.Onb_Row.AddRange(rows);
            return upload;
        }

        public Task SetUploadCountsAsync(string brCode, decimal uploadId, int rows, int errors, int warnings) =>
            CSISContext.Onb_Upload.Where(x => x.BrCode == brCode && x.Upload_Id == uploadId)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Row_Count, rows).SetProperty(x => x.Error_Count, errors)
                    .SetProperty(x => x.Warning_Count, warnings));

        public Task<List<Onb_Issue>> GetIssuesAsync(string brCode, decimal onbId) =>
            CSISContext.Onb_Issue.AsNoTracking().Where(x => x.BrCode == brCode && x.Onb_Id == onbId)
                .OrderBy(x => x.Issue_No).ToListAsync();

        public async Task ReplaceIssuesAsync(string brCode, decimal onbId, IReadOnlyList<Onb_Issue> issues)
        {
            await CSISContext.Onb_Issue.Where(x => x.BrCode == brCode && x.Onb_Id == onbId).ExecuteDeleteAsync();
            CSISContext.Onb_Issue.AddRange(issues);
        }

        public async Task AddAuditAsync(string brCode, decimal onbId, string evt, string? detail, decimal? usrId, DateTime now)
        {
            // Several audit rows can be added before one save; count the ones still in the change tracker.
            var max = await CSISContext.Onb_Audit.Where(x => x.BrCode == brCode).MaxAsync(x => (decimal?)x.Audit_Id);
            var pending = CSISContext.ChangeTracker.Entries<Onb_Audit>()
                .Where(e => e.State == EntityState.Added && e.Entity.BrCode == brCode).Select(e => (decimal?)e.Entity.Audit_Id).Max();
            CSISContext.Onb_Audit.Add(new Onb_Audit
            {
                Audit_Id = BranchScopedId.Next(brCode, pending > max ? pending : max),
                Onb_Id = onbId, BrCode = brCode, Event = evt, Detail = detail, Usr_Id = usrId, At = now
            });
        }

        public void SetSessionStatus(Onb_Session session, string status) => session.Status = status;

        public async Task<Dictionary<decimal, string>> GetUserNamesAsync(IReadOnlyCollection<decimal> ids) =>
            ids.Count == 0 ? new() :
            (await CSISContext.Users.AsNoTracking().Where(x => ids.Contains(x.Id))
                .Select(x => new { x.Id, x.Username, x.First_Name, x.Last_Name }).ToListAsync())
            .ToDictionary(x => x.Id, x => string.IsNullOrWhiteSpace($"{x.First_Name} {x.Last_Name}") ? x.Username ?? x.Id.ToString()
                : $"{x.First_Name} {x.Last_Name}".Trim());

        // ================================================================ template society (§6 pre-fill)

        public async Task<OnboardingTemplateMastersVM> GetTemplateMastersAsync(string brCode)
        {
            var db = CSISContext;
            var m = new OnboardingTemplateMastersVM { BrCode = brCode };
            m.Groups = await db.Fin_Ledger_Grp.AsNoTracking().Where(x => x.BrCode == brCode && !x.Grp_Delete)
                .OrderBy(x => x.Grp_SlNo).ThenBy(x => x.Grp_Id)
                .Select(x => new OnbMasterGroup(x.Grp_Id, x.Grp_Name, x.Fnl_Id, x.Grp_SlNo)).ToListAsync();
            m.Ledgers = await db.Fin_Ledger.AsNoTracking().Where(x => x.BrCode == brCode && !x.Led_Delete)
                .OrderBy(x => x.Led_Id)
                .Select(x => new OnbMasterLedger(x.Led_Id, x.Led_No, x.Led_Name, x.Grp_Id)).ToListAsync();
            m.General = await db.Map_General.AsNoTracking().Where(x => x.BrCode == brCode)
                .Select(x => new OnbMasterGeneral(x.Cash_Led_Id, x.ShareCapital_Led_Id, x.Dividend_Led_Id, x.ThriftDeposit_DMId,
                    x.FamilyWelfareDepsitDM_Id, x.IsMemNo, x.TSISRetirementAgeInMonths, x.MaxLoanLimit, x.MinInstalmentsForLoan,
                    x.ShareCapitalPercentageOnLoanOS, x.DemandRestrictedAmount, x.IsFDIntCalcOnMonthBasis)).FirstOrDefaultAsync();
            m.Banks = await db.Map_Banks.AsNoTracking().Where(x => x.BrCode == brCode)
                .Select(x => new OnbMasterBank(x.Led_Id, x.AccountNo)).ToListAsync();
            m.Suspense = await db.Map_SuspenseAccounts.AsNoTracking().Where(x => x.BrCode == brCode)
                .Select(x => new OnbMasterSuspense(x.Led_Id, x.Sus_Type, x.IntCalc_Application, x.IntLed_Id)).ToListAsync();
            m.Offices = await db.Refer_Data.AsNoTracking().Where(x => x.BrCode == brCode && x.ReferType == 3 && !x.ReferDelete)
                .OrderBy(x => x.ReferId)
                .Select(x => new OnbMasterOffice(x.ReferId, x.ReferName, x.ReferFactoryRecovery, x.ReferNotes)).ToListAsync();

            // deposit_roi_templates: projected column by column (its usr_id / yr_id overflow the entity's int).
            var rates = await db.Deposit_Roi_Templates.AsNoTracking().Where(x => x.BrCode == brCode && x.is_Active)
                .Select(x => new { x.Deposit_Id, x.Wef, x.Interest_Rate, x.Penal_Interest_Rate, x.Roi_Id }).ToListAsync();
            var deposits = await db.Deposit_Masters.AsNoTracking().Where(x => x.BrCode == brCode && x.Is_Active)
                .OrderBy(x => x.Deposit_Id)
                .Select(x => new
                {
                    x.Deposit_Id, x.Deposit_Name, x.Led_Id, x.Interest_Led_id, x.PI_Led_Id, x.Percentage, x.Maximum_Amount, x.Fixed_Amount,
                    x.Frequency, x.Demand_Month, x.Percentage_Towards_Other_Ledger, x.Other_Led_Id, x.Is_Option_Allowed,
                    x.Is_Arrear_Demand_Applicable, x.Interest_Calculation_Period
                }).ToListAsync();
            m.Deposits = deposits.Select(d =>
            {
                var rate = rates.Where(r => r.Deposit_Id == d.Deposit_Id).OrderByDescending(r => r.Wef).ThenByDescending(r => r.Roi_Id).FirstOrDefault();
                return new OnbMasterDeposit(d.Deposit_Id, d.Deposit_Name, d.Led_Id, d.Interest_Led_id, d.PI_Led_Id, d.Percentage,
                    d.Maximum_Amount, d.Fixed_Amount, d.Frequency, d.Demand_Month, d.Percentage_Towards_Other_Ledger, d.Other_Led_Id,
                    d.Is_Option_Allowed, d.Is_Arrear_Demand_Applicable, d.Interest_Calculation_Period,
                    rate?.Interest_Rate, rate?.Penal_Interest_Rate, rate?.Wef);
            }).ToList();

            m.LoanSchemes = await db.Loan_Schemes.AsNoTracking().Where(x => x.BrCode == brCode && !x.Scheme_Delete)
                .OrderBy(x => x.Scheme_Id)
                .Select(x => new OnbMasterLoanScheme(x.Scheme_Id, x.Scheme_Name, x.Loan_Type, x.Inst_Type, x.PrlLed_Id, x.IntLed_Id,
                    x.PILed_Id, x.MaximumLoanAmount, x.MaximumPrincipalPeriod, x.LoanNoStartWith, x.IssurityMemberRequired)).ToListAsync();
            m.LoanRates = await db.Loan_Roi_Template.AsNoTracking().Where(x => x.BrCode == brCode && !x.RoiTemplate_Delete)
                .OrderBy(x => x.Scheme_Id).ThenBy(x => x.Wef)
                .Select(x => new OnbMasterLoanRate(x.Scheme_Id, x.Wef, x.Roi, x.Pi)).ToListAsync();
            m.TdSchemes = await db.TermDeposit_Schemes.AsNoTracking().Where(x => x.BrCode == brCode && !x.TDScheme_Delete)
                .OrderBy(x => x.TDScheme_Id)
                .Select(x => new OnbMasterTdScheme(x.TDScheme_Id, x.TDScheme_Name, x.TDSchemeType, x.MinimumPeriod, x.MaximumPeriod,
                    x.PeriodType, x.Led_Id, x.IntLed_Id, x.PiLed_Id)).ToListAsync();
            m.TdRates = await db.TermDeposit_Roi_Template.AsNoTracking().Where(x => x.BrCode == brCode && !x.TDRoi_Delete)
                .OrderBy(x => x.TDScheme_Id).ThenBy(x => x.Wef).ThenBy(x => x.PeriodType).ThenBy(x => x.PeriodBegin)
                .Select(x => new OnbMasterTdRate(x.TDScheme_Id, x.Wef, x.PeriodBegin, x.PeriodEnd, x.PeriodType, x.Roi, x.PenalRateForRD)).ToListAsync();
            m.DepositRules = await db.TermDeposit_FcTemplate.AsNoTracking().Where(x => x.BrCode == brCode && !x.TDfc_Delete)
                .Select(x => new OnbMasterDepositRule("FC", x.TD_Type, x.TDfc_Wef, x.TDfc_Roi)).ToListAsync();
            m.DepositRules.AddRange(await db.TermDeposit_LoanEligibleTemplate.AsNoTracking().Where(x => x.BrCode == brCode && !x.TD_Delete)
                .Select(x => new OnbMasterDepositRule("LE", x.TD_Type, x.Wef_Date, x.Elig_Per)).ToListAsync());
            m.Priorities = await db.Mem_CollectionPriority.AsNoTracking().Where(x => x.BrCode == brCode && x.Is_Active)
                .OrderBy(x => x.PriorityNo)
                .Select(x => new OnbMasterPriority(x.PriorityNo ?? 0, x.PriorityType, x.Scheme_Id, x.Deposit_Id, x.PriorityLed_Id)).ToListAsync();
            m.Components = await db.Pay_Components.AsNoTracking().Where(x => x.BrCode == brCode)
                .OrderBy(x => x.Display_Order).ThenBy(x => x.Component_Id)
                .Select(x => new OnbMasterComponent(x.Component_Code, x.Component_Name, x.Component_Type, x.Led_Id, x.Calculation_Method,
                    x.Calculation_Basis, x.Maximum_Amount, x.Is_DA_Applicable, x.Display_Order)).ToListAsync();
            m.PayTemplate = await db.Pay_Template.AsNoTracking().Where(x => x.BrCode == brCode).OrderByDescending(x => x.PayTemplate_Id)
                .Select(x => new OnbMasterPayTemplate(x.Wef, x.DA_Percent, x.PF_Percent, x.PF_Roi, x.Salary_Led_Id, x.Emp_PF_Led_Id,
                    x.Banks_PF_Led_Id, x.Int_On_PF_Led_Id, x.ExGratia_Led_Id, x.Bonus_Led_Id)).FirstOrDefaultAsync();
            m.PayInfo = await db.Pay_Gen_Info.AsNoTracking().Where(x => x.BrCode == brCode && !x.Pay_Info_Delete)
                .OrderBy(x => x.Pay_Info_Type).ThenBy(x => x.Pay_Info_Id)
                .Select(x => new OnbMasterPayInfo(x.Pay_Info_Type, x.Pay_Info_Name)).ToListAsync();
            return m;
        }
    }
}
