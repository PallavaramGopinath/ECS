using System.Security.Cryptography;
using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility.Enums;
using Npgsql;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>ECS society onboarding (spec 37). See <see cref="IOnboardingHandler"/>.</summary>
    public class OnboardingHandler : IOnboardingHandler
    {
        /// <summary>Postgres "undefined_table": 37-onboarding.sql has not created the staging tables yet.</summary>
        const string UndefinedTable = "42P01";

        readonly IUnitOfWork _unitOfWork;

        public OnboardingHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        // Spec 37 §3.3. Steps with a workbook in OnboardingSchema are available; the others come in later slices.
        static readonly (int Step, string? Workbook, string Title, string Description)[] Steps =
        [
            (1, OnboardingSchema.Setup, "Setup", "Chart of accounts, loan and deposit schemes, interest rates, pay offices and society settings."),
            (2, OnboardingSchema.Ledgers, "Ledger openings", "The opening trial balance as at the day before you start using the application."),
            (3, "MEMBERS", "Members", "Member details, share capital, dividend payable, suspense accounts, deposits and interest payable."),
            (4, "LOANS", "Member loans", "Principal outstanding and overdue, and interest and penal interest receivable, for every live loan."),
            (5, "DEPOSITS", "Fixed and recurring deposits", "Deposits, joint holders, loans on deposits and the deposits pledged for them."),
            (6, "EMPLOYEES", "Employees", "Staff, pay structure, provident fund, staff loans and staff suspense accounts."),
            (7, null, "Verify and tally", "Check every balance against its ledger opening and download the discrepancy report."),
            (8, null, "Declaration and completion", "Certify the figures and complete onboarding; the full application then opens."),
        ];

        public Task<bool> IsOnboardingCompleteAsync(string? brCode) =>
            _unitOfWork.Onboarding.IsOnboardingCompleteAsync(brCode);

        public async Task<OnboardingStatusDto> GetStatusAsync(string brCode)
        {
            var society = await _unitOfWork.General.GetSocietyData(brCode);
            return new OnboardingStatusDto
            {
                BrCode = brCode,
                SocietyName = string.IsNullOrWhiteSpace(society?.Bank_Name) ? null : society.Bank_Name.Trim(),
                IsOnboardingComplete = await _unitOfWork.Onboarding.IsOnboardingCompleteAsync(brCode)
            };
        }

        // ================================================================ session

        public async Task<OnboardingSessionDto> GetSessionAsync(EcsUserContextVM ctx)
        {
            var (society, isEcs, complete) = await SocietyAsync(ctx.BrCode);
            var dto = new OnboardingSessionDto
            {
                BrCode = ctx.BrCode,
                SocietyName = society,
                IsOnboardingComplete = complete,
                CanEdit = isEcs && !complete && ctx.IsAdmin
            };
            Onb_Session? session;
            try
            {
                session = await _unitOfWork.Onboarding.GetSessionAsync(ctx.BrCode);
                if (session == null && dto.CanEdit) session = await CreateSessionAsync(ctx);
            }
            catch (Exception ex) when (ex.GetBaseException() is PostgresException { SqlState: UndefinedTable })
            {
                dto.CanEdit = false;
                dto.Message = "The onboarding tables are not set up on this database yet. Ask your platform team to run 37-onboarding.sql.";
                dto.Steps = Steps.Select(s => new OnboardingStepDto { Step = s.Step, Workbook = s.Workbook, Title = s.Title, Description = s.Description }).ToList();
                return dto;
            }
            if (!isEcs && !complete) dto.Message = "Onboarding is available to Employees' Thrift and Credit Societies only.";
            await FillSessionAsync(dto, session);
            return dto;
        }

        async Task FillSessionAsync(OnboardingSessionDto dto, Onb_Session? session)
        {
            var uploads = session == null ? [] : await _unitOfWork.Onboarding.GetCurrentUploadsAsync(dto.BrCode, session.Onb_Id);
            var issues = session == null ? [] : await _unitOfWork.Onboarding.GetIssuesAsync(dto.BrCode, session.Onb_Id);
            var names = await _unitOfWork.Onboarding.GetUserNamesAsync(uploads.Where(u => u.Uploaded_By != null).Select(u => u.Uploaded_By!.Value).Distinct().ToList());
            dto.HasSession = session != null;
            if (session != null)
            {
                dto.CutoverDate = session.Cutover_Date;
                dto.PositionDate = session.Position_Date;
                dto.Status = session.Status;
            }
            dto.Errors = issues.Count(i => i.Severity == "E");
            dto.Warnings = issues.Count(i => i.Severity == "W");
            var setup = uploads.FirstOrDefault(u => u.Workbook == OnboardingSchema.Setup);
            dto.Steps = Steps.Select(s =>
            {
                var schema = OnboardingSchema.Workbook(s.Workbook);
                var step = new OnboardingStepDto { Step = s.Step, Workbook = s.Workbook, Title = s.Title, Description = s.Description, Available = schema != null };
                if (schema == null) return step;
                var upload = uploads.FirstOrDefault(u => u.Workbook == schema.Code);
                var mine = issues.Where(i => i.Workbook == schema.Code).ToList();
                step.Errors = mine.Count(i => i.Severity == "E");
                step.Warnings = mine.Count(i => i.Severity == "W");
                step.Status = upload == null ? "NOT_STARTED" : step.Errors > 0 ? "ERRORS" : step.Warnings > 0 ? "WARNINGS" : "OK";
                step.FileName = upload?.File_Name;
                step.UploadedAt = upload?.Uploaded_At;
                step.UploadedBy = upload?.Uploaded_By is { } by ? names.GetValueOrDefault(by) : null;
                var layout = OnbStagedWorkbook.ParseLayout(upload?.Sheet_Columns);
                step.Rows = layout.Values.Sum(l => l.Rows);
                step.Sheets = schema.Sheets.Select(sh => new OnboardingSheetCountDto
                {
                    Sheet = sh.Id,
                    Title = sh.Title,
                    Rows = layout.TryGetValue(sh.Id, out var l) ? l.Rows : 0,
                    Errors = mine.Count(i => i.Sheet == sh.Id && i.Severity == "E"),
                    Warnings = mine.Count(i => i.Sheet == sh.Id && i.Severity == "W"),
                }).ToList();
                if (!dto.CanEdit) step.BlockedReason = dto.IsOnboardingComplete ? "Onboarding is complete." : dto.Message ?? "Only the society's Admin can do this.";
                else if (schema.Code == OnboardingSchema.Ledgers && (setup == null || setup.Error_Count > 0))
                    step.BlockedReason = "Upload a Setup workbook without errors first; this template lists its ledgers.";
                step.Enabled = step.BlockedReason == null;
                return step;
            }).ToList();
        }

        async Task<Onb_Session> CreateSessionAsync(EcsUserContextVM ctx)
        {
            // Spec 37 §3.1 has the platform team set the cut-over date when it creates the society. Until that step exists the
            // cut-over is the start of the society's current financial year (a 1 April go-live).
            var start = await _unitOfWork.Onboarding.GetYearStartAsync(ctx.BrCode, ctx.YrId)
                ?? (ctx.YrBeginningDate == DateTime.MinValue ? (DateTime?)null : ctx.YrBeginningDate)
                ?? throw new OnboardingException("The society has no financial year yet. Ask your platform team to create it.");
            var now = DateTime.Now;
            var session = await _unitOfWork.Onboarding.AddSessionAsync(ctx.BrCode, ctx.YrId, start, ctx.UsrId, now);
            await _unitOfWork.Onboarding.AddAuditAsync(ctx.BrCode, session.Onb_Id, "SESSION_CREATED", $"Cut-over {start:dd-MM-yyyy}", ctx.UsrId, now);
            await _unitOfWork.CompleteAsync();
            return session;
        }

        async Task<(string? Name, bool IsEcs, bool Complete)> SocietyAsync(string brCode)
        {
            var society = await _unitOfWork.General.GetSocietyData(brCode);
            var complete = await _unitOfWork.Onboarding.IsOnboardingCompleteAsync(brCode);
            return (string.IsNullOrWhiteSpace(society?.Bank_Name) ? null : society.Bank_Name.Trim(),
                (society?.Bank_Type ?? 0).ToInstitutionType() == InstitutionType.ECS, complete);
        }

        /// <summary>The session, for a caller allowed to change it.</summary>
        async Task<(Onb_Session Session, string? Society)> EditableSessionAsync(EcsUserContextVM ctx)
        {
            var (society, isEcs, complete) = await SocietyAsync(ctx.BrCode);
            if (!isEcs) throw new OnboardingException("Onboarding is available to Employees' Thrift and Credit Societies only.");
            if (complete) throw new OnboardingException("Onboarding is complete for this society; the workbooks can no longer be changed.");
            if (!ctx.IsAdmin) throw new OnboardingException("Only the society's Admin can download templates and upload workbooks.");
            var session = await _unitOfWork.Onboarding.GetSessionAsync(ctx.BrCode) ?? await CreateSessionAsync(ctx);
            if (session.Status == "COMPLETE") throw new OnboardingException("Onboarding is complete for this society.");
            return (session, society);
        }

        static OnbWorkbook Workbook(string code) =>
            OnboardingSchema.Workbook(code) ?? throw new OnboardingException($"There is no workbook '{code}' yet.");

        // ================================================================ templates

        public async Task<OnboardingFile> GetTemplateAsync(string workbook, EcsUserContextVM ctx, string? templateBrCode)
        {
            var wb = Workbook(workbook);
            var (session, society) = await EditableSessionAsync(ctx);
            var context = new OnboardingTemplateWriter.Context(ctx.BrCode, society, session.Cutover_Date, DateTime.Now);
            if (wb.Code == OnboardingSchema.Setup)
            {
                var prefill = string.IsNullOrWhiteSpace(templateBrCode) ? null
                    : OnboardingTemplateDefaults.Build(await _unitOfWork.Onboarding.GetTemplateMastersAsync(templateBrCode.Trim()));
                return new OnboardingFile(OnboardingTemplateWriter.Write(wb, context, prefill), wb.FileName);
            }

            // Later workbooks list the society's own codes, from its staged Setup (§3.3).
            var uploads = await _unitOfWork.Onboarding.GetCurrentUploadsAsync(ctx.BrCode, session.Onb_Id);
            var setup = uploads.FirstOrDefault(u => u.Workbook == OnboardingSchema.Setup);
            if (setup == null || setup.Error_Count > 0)
                throw new OnboardingException("Upload a Setup workbook without errors first; this template is built from it.");
            var staged = await StagedAsync([setup]);
            var result = OnboardingValidator.Validate(session.Cutover_Date, staged);
            var ledgers = result.Ledgers.Values.OrderBy(l => l.ExcelRow).ToList();
            var rows = new Dictionary<string, List<Dictionary<string, object?>>>
            {
                ["B1"] = ledgers.Select(l => new Dictionary<string, object?> { ["Ledger Code"] = l.Code, ["Ledger Name"] = l.Name }).ToList()
            };
            var codes = new Dictionary<string, IReadOnlyList<string>> { ["S2"] = ledgers.Select(l => l.Code).ToList() };
            return new OnboardingFile(OnboardingTemplateWriter.Write(wb, context, rows, codes), wb.FileName);
        }

        // ================================================================ upload and validation

        public async Task<OnboardingUploadResultDto> UploadAsync(string workbook, byte[] file, string fileName, EcsUserContextVM ctx)
        {
            var wb = Workbook(workbook);
            var (session, _) = await EditableSessionAsync(ctx);
            if (wb.Code != OnboardingSchema.Setup)
            {
                var setup = (await _unitOfWork.Onboarding.GetCurrentUploadsAsync(ctx.BrCode, session.Onb_Id))
                    .FirstOrDefault(u => u.Workbook == OnboardingSchema.Setup);
                if (setup == null || setup.Error_Count > 0)
                    throw new OnboardingException("Upload a Setup workbook without errors first.");
            }

            var read = OnboardingWorkbookReader.Read(new MemoryStream(file), fileName, wb, ctx.BrCode);
            if (read.Fatal != null) return new OnboardingUploadResultDto { Success = false, Message = read.Fatal };
            var staged = read.Workbook!;

            var now = DateTime.Now;
            var rows = staged.Sheets.Values.SelectMany(sheet => sheet.Rows.Select(r => new Onb_Row
            {
                Sheet = sheet.Id,
                Excel_Row = r.ExcelRow,
                Key_Text = KeyText(wb.Sheet(sheet.Id)!, r),
                Data = JsonSerializer.Serialize(r.Cells)
            })).ToList();

            OnbValidationResult result;
            _unitOfWork.BeginTransaction();
            try
            {
                var upload = await _unitOfWork.Onboarding.AddUploadAsync(new Onb_Upload
                {
                    Onb_Id = session.Onb_Id,
                    BrCode = ctx.BrCode,
                    Workbook = wb.Code,
                    Template_Version = read.TemplateVersion,
                    File_Name = Path.GetFileName(fileName),
                    File_Sha256 = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant(),
                    File_Bytes = file,
                    Sheet_Columns = staged.LayoutJson(),
                    Uploaded_By = ctx.UsrId,
                    Uploaded_At = now,
                    Row_Count = rows.Count
                }, rows);
                await _unitOfWork.CompleteAsync();

                result = await RevalidateAsync(session);
                if (session.Status is "INVITED" or "VERIFIED") _unitOfWork.Onboarding.SetSessionStatus(session, "IN_PROGRESS");
                await _unitOfWork.Onboarding.AddAuditAsync(ctx.BrCode, session.Onb_Id, "UPLOAD",
                    $"{wb.Code} {upload.File_Name}: {rows.Count} rows, {result.Errors(wb.Code)} errors, {result.Warnings(wb.Code)} warnings",
                    ctx.UsrId, now);
                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
            }
            catch
            {
                _unitOfWork.RollBack();
                throw;
            }

            int errors = result.Errors(wb.Code), warnings = result.Warnings(wb.Code);
            var dto = await GetSessionAsync(ctx);
            return new OnboardingUploadResultDto
            {
                Success = true,
                Message = $"{wb.Title}: {rows.Count} rows read. " + (errors > 0 ? $"{errors} error(s) to correct" : "No errors")
                    + (warnings > 0 ? $", {warnings} warning(s) to review." : "."),
                Session = dto
            };
        }

        /// <summary>Spec 37 §12: validates every current upload of the session and rewrites its issues and counts.
        /// Acknowledgements carry over to the same issue (code, sheet, row, column and value) in the new run.</summary>
        async Task<OnbValidationResult> RevalidateAsync(Onb_Session session)
        {
            var brCode = session.BrCode!;
            var uploads = await _unitOfWork.Onboarding.GetCurrentUploadsAsync(brCode, session.Onb_Id);
            var staged = await StagedAsync(uploads);
            var result = OnboardingValidator.Validate(session.Cutover_Date, staged);

            var old = await _unitOfWork.Onboarding.GetIssuesAsync(brCode, session.Onb_Id);
            var acks = old.Where(i => i.Ack_At != null)
                .GroupBy(i => (i.Issue_Code, i.Sheet, i.Excel_Row, i.Column_Name, i.Masked_Value))
                .ToDictionary(g => g.Key, g => g.First());
            var uploadOf = uploads.ToDictionary(u => u.Workbook, u => u.Upload_Id);
            var issues = result.Issues.Select((i, n) =>
            {
                acks.TryGetValue((i.Code, i.Sheet, i.ExcelRow, i.Column, i.Value), out var ack);
                return new Onb_Issue
                {
                    Onb_Id = session.Onb_Id,
                    Issue_No = n + 1,
                    Upload_Id = uploadOf.TryGetValue(i.Workbook, out var id) ? id : null,
                    BrCode = brCode,
                    Workbook = i.Workbook,
                    Sheet = i.Sheet,
                    Excel_Row = i.ExcelRow,
                    Column_Name = i.Column,
                    Masked_Value = i.Value,
                    Severity = i.Severity.ToString(),
                    Issue_Code = i.Code,
                    Message = i.Message,
                    How_To_Fix = i.HowToFix,
                    Ack_By = i.Severity == 'W' ? ack?.Ack_By : null,
                    Ack_At = i.Severity == 'W' ? ack?.Ack_At : null
                };
            }).ToList();
            await _unitOfWork.Onboarding.ReplaceIssuesAsync(brCode, session.Onb_Id, issues);
            foreach (var u in uploads)
                await _unitOfWork.Onboarding.SetUploadCountsAsync(brCode, u.Upload_Id,
                    OnbStagedWorkbook.ParseLayout(u.Sheet_Columns).Values.Sum(l => l.Rows), result.Errors(u.Workbook), result.Warnings(u.Workbook));
            return result;
        }

        /// <summary>Rebuilds staged workbooks from the staging tables (no file needed).</summary>
        async Task<List<OnbStagedWorkbook>> StagedAsync(IReadOnlyList<Onb_Upload> uploads)
        {
            if (uploads.Count == 0) return [];
            var rows = await _unitOfWork.Onboarding.GetRowsAsync(uploads[0].BrCode!, uploads.Select(u => u.Upload_Id).ToList());
            return uploads.Select(u =>
            {
                var layout = OnbStagedWorkbook.ParseLayout(u.Sheet_Columns);
                var wb = new OnbStagedWorkbook { Code = u.Workbook, UploadId = u.Upload_Id };
                foreach (var (sheet, l) in layout)
                    wb.Sheets[sheet] = new OnbStagedSheet
                    {
                        Id = sheet,
                        Layout = l,
                        Rows = rows.Where(r => r.Upload_Id == u.Upload_Id && r.Sheet == sheet)
                            .Select(r => new OnbStagedRow(r.Excel_Row, JsonSerializer.Deserialize<Dictionary<string, string>>(r.Data) ?? new()))
                            .ToList()
                    };
                return wb;
            }).ToList();
        }

        static string? KeyText(OnbSheet sheet, OnbStagedRow row)
        {
            var columns = sheet.IsSettings ? ["Setting"] : sheet.KeyColumns;
            var key = string.Join(" / ", columns.Select(c => row[c] ?? ""));
            return key.Trim(' ', '/').Length == 0 ? null : key.Length <= 100 ? key : key[..100];
        }

        // ================================================================ reading back

        public async Task<OnboardingIssuePageDto> GetIssuesAsync(EcsUserContextVM ctx, string? workbook, string? sheet, string? severity, int skip, int take)
        {
            var session = await _unitOfWork.Onboarding.GetSessionAsync(ctx.BrCode);
            if (session == null) return new OnboardingIssuePageDto();
            var issues = (await _unitOfWork.Onboarding.GetIssuesAsync(ctx.BrCode, session.Onb_Id))
                .Where(i => string.IsNullOrEmpty(workbook) || string.Equals(i.Workbook, workbook, StringComparison.OrdinalIgnoreCase))
                .Where(i => string.IsNullOrEmpty(sheet) || string.Equals(i.Sheet, sheet, StringComparison.OrdinalIgnoreCase))
                .Where(i => string.IsNullOrEmpty(severity) || string.Equals(i.Severity, severity, StringComparison.OrdinalIgnoreCase))
                .OrderBy(i => i.Severity == "E" ? 0 : 1).ThenBy(i => SheetOrder(i.Workbook, i.Sheet)).ThenBy(i => i.Excel_Row ?? 0).ThenBy(i => i.Issue_No)
                .ToList();
            return new OnboardingIssuePageDto
            {
                Total = issues.Count,
                Items = issues.Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 500)).Select(i => new OnboardingIssueDto
                {
                    Workbook = i.Workbook ?? "",
                    Sheet = i.Sheet,
                    ExcelRow = i.Excel_Row,
                    Column = i.Column_Name,
                    Value = i.Masked_Value,
                    Severity = i.Severity,
                    Code = i.Issue_Code,
                    Message = i.Message,
                    HowToFix = i.How_To_Fix
                }).ToList()
            };
        }

        static int SheetOrder(string? workbook, string? sheet)
        {
            var wbIndex = OnboardingSchema.Workbooks.ToList().FindIndex(w => w.Code == workbook);
            var wb = wbIndex < 0 ? null : OnboardingSchema.Workbooks[wbIndex];
            var sheetIndex = wb?.Sheets.ToList().FindIndex(s => s.Id == sheet) ?? -1;
            return (wbIndex < 0 ? 99 : wbIndex) * 100 + (sheetIndex < 0 ? 99 : sheetIndex);
        }

        public async Task<OnboardingFile> GetMyUploadAsync(string workbook, EcsUserContextVM ctx)
        {
            var wb = Workbook(workbook);
            if (!ctx.IsAdmin) throw new OnboardingException("Only the society's Admin can download the uploaded workbooks.");
            var session = await _unitOfWork.Onboarding.GetSessionAsync(ctx.BrCode)
                ?? throw new OnboardingException("Nothing has been uploaded yet.");
            var upload = await _unitOfWork.Onboarding.GetCurrentUploadFileAsync(ctx.BrCode, session.Onb_Id, wb.Code);
            if (upload?.File_Bytes == null) throw new OnboardingException($"No {wb.Title} workbook has been uploaded yet.");
            return new OnboardingFile(upload.File_Bytes, upload.File_Name ?? wb.FileName);
        }

        public async Task<OnboardingFile> GetReportAsync(EcsUserContextVM ctx)
        {
            var dto = await GetSessionAsync(ctx);
            if (!dto.HasSession) throw new OnboardingException("Onboarding has not started yet.");
            var session = (await _unitOfWork.Onboarding.GetSessionAsync(ctx.BrCode))!;
            var uploads = await _unitOfWork.Onboarding.GetCurrentUploadsAsync(ctx.BrCode, session.Onb_Id);
            var issues = await _unitOfWork.Onboarding.GetIssuesAsync(ctx.BrCode, session.Onb_Id);
            var names = await _unitOfWork.Onboarding.GetUserNamesAsync(issues.Where(i => i.Ack_By != null).Select(i => i.Ack_By!.Value).Distinct().ToList());
            var lines = dto.Steps.Where(s => s.Available).Select(s => new OnbReportUpload(s.Workbook!, s.Title, s.FileName, s.UploadedBy,
                s.UploadedAt, uploads.FirstOrDefault(u => u.Workbook == s.Workbook)?.Template_Version, s.Rows, s.Errors, s.Warnings, s.Status)).ToList();
            var overall = lines.Any(l => l.Status == "NOT_STARTED") ? "Not all workbooks are uploaded"
                : dto.Errors > 0 ? "Errors to correct" : dto.Warnings > 0 ? "Warnings to acknowledge" : "No issues";
            var items = issues.Select(i => new OnbReportIssue(
                new OnbIssueItem(i.Workbook ?? "", i.Sheet, i.Excel_Row, i.Column_Name, i.Masked_Value, i.Severity.FirstOrDefault('E'),
                    i.Issue_Code, i.Message, i.How_To_Fix),
                i.Ack_By is { } by ? names.GetValueOrDefault(by) : null, i.Ack_At)).ToList();
            var now = DateTime.Now;
            return new OnboardingFile(
                OnboardingReportWriter.Write(ctx.BrCode, dto.SocietyName, session.Cutover_Date, now, overall, lines, items),
                OnboardingReportWriter.FileName(ctx.BrCode, now));
        }
    }
}
