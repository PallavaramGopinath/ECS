using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers; // ControllerExtensions.GetUserInfoDto
using Infin8.Coapp.Utility.Enums;
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http.HttpResults;
using Infin8.Coapp.UI.Components;
using Infin8.Coapp.UI.Reporting;
using System.Globalization;

namespace Infin8.Coapp.API.Controllers
{
    /// <summary>
    /// ECS Loan Sanction (spec 06 §7.3). Every write endpoint takes BrCode / user / year / business day
    /// from the caller's claims and is gated server-side to ECS societies.
    /// </summary>
    [Route("api/loansanction")]
    [ApiController]
    [Authorize]
    public class LoanSanctionController : ControllerBase
    {
        private const string OfficeNoteReportName = "Loan Sanction Office Note";
        private const string DisbursementRoles = "Admin,Checker";

        readonly IEcsLoanSanctionHandler _sanctionHandler;
        readonly IEcsLoanDisbursementHandler _disbursementHandler;
        readonly IEcsLoanRecoveryHandler _recoveryHandler;
        readonly IFinLedgerHandler _finLedgerHandler;
        readonly IGeneralHandler _generalHandler;
        readonly IReportsHandler _reportsHandler;
        readonly IWebHostEnvironment _webHostEnvironment;

        public LoanSanctionController(IEcsLoanSanctionHandler sanctionHandler, IFinLedgerHandler finLedgerHandler,
            IGeneralHandler generalHandler, IReportsHandler reportsHandler, IWebHostEnvironment webHostEnvironment,
            IEcsLoanDisbursementHandler disbursementHandler, IEcsLoanRecoveryHandler recoveryHandler)
        {
            _sanctionHandler = sanctionHandler;
            _disbursementHandler = disbursementHandler;
            _recoveryHandler = recoveryHandler;
            _finLedgerHandler = finLedgerHandler;
            _generalHandler = generalHandler;
            _reportsHandler = reportsHandler;
            _webHostEnvironment = webHostEnvironment;
        }

        [HttpGet("DisbursementVoucher/{vocId:decimal}")]
        [Authorize(Roles = DisbursementRoles)]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IResult> DisbursementVoucher(decimal vocId)
        {
            var branch = UserContext().BrCode;
            if (!await IsEcsAsync(branch)) return Results.Forbid();
            var voucher = await _disbursementHandler.GetPostedVoucherAsync(vocId, branch);
            if (voucher == null || !HasIssuedVouchers(voucher))
                return Results.Text("This posted disbursement voucher is unavailable.", statusCode: StatusCodes.Status404NotFound);
            if (!VoucherBalances(voucher))
                return Results.Text("The posted voucher totals need review before printing.", statusCode: StatusCodes.Status409Conflict);

            var (statement, neftMessage) = await GetValidatedNeftAsync(voucher, branch);
            return new RazorComponentResult<PostedVoucherPrint>(new
            {
                Voucher = voucher, SocietyName = await _generalHandler.GetSocietyName(branch),
                NeftStatement = statement, NeftMessage = neftMessage,
                DisbursedLoans = await _disbursementHandler.GetPostedLoansAsync(vocId, branch)
            });
        }

        [HttpGet("DisbursementNeft/{vocId:decimal}/{format}")]
        [Authorize(Roles = DisbursementRoles)]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IResult> DisbursementNeft(decimal vocId, string format)
        {
            var branch = UserContext().BrCode;
            if (!await IsEcsAsync(branch)) return Results.Forbid();
            if (format is not ("xlsx" or "csv" or "covering-letter")) return Results.NotFound();

            var voucher = await _disbursementHandler.GetPostedVoucherAsync(vocId, branch);
            if (voucher == null || !HasIssuedVouchers(voucher))
                return Results.Text("This posted disbursement voucher is unavailable.", statusCode: StatusCodes.Status404NotFound);
            if (!VoucherBalances(voucher))
                return Results.Text("The posted voucher totals need review before exporting.", statusCode: StatusCodes.Status409Conflict);

            var (statement, message) = await GetValidatedNeftAsync(voucher, branch);
            if (statement is not { Bank: EcsNeftBank.Tnsc })
                return Results.Text(message ?? "No TNSC Bank NEFT statement is available for this voucher.",
                    statusCode: StatusCodes.Status404NotFound);

            var id = vocId.ToString(CultureInfo.InvariantCulture);
            return format switch
            {
                "xlsx" => Results.File(EcsTnscNeftExport.StatementExcel(statement), SingleSheetWorkbook.ContentType,
                    $"TNSC-NEFT-{id}.xlsx"),
                "csv" => Results.File(EcsTnscNeftExport.StatementCsv(statement), "text/csv; charset=utf-8",
                    $"TNSC-NEFT-{id}.csv"),
                _ => Results.File(EcsTnscNeftExport.CoveringExcel(statement, voucher.Voc_No, voucher.Voc_Date,
                        await _disbursementHandler.GetPostedLoansAsync(vocId, branch)), SingleSheetWorkbook.ContentType,
                    $"TNSC-NEFT-Covering-Letter-{id}.xlsx")
            };
        }

        private static bool HasIssuedVouchers(PostedVoucherPrintVM voucher) =>
            voucher.Amount > 0 && voucher.HasReceipt && voucher.HasPayment;

        private static bool VoucherBalances(PostedVoucherPrintVM voucher)
        {
            var amount = Math.Round((decimal)voucher.Amount, 2);
            return Math.Round(voucher.Total(true), 2) == amount && Math.Round(voucher.Total(false), 2) == amount;
        }

        private async Task<(EcsNeftStatementVM? Statement, string? Message)> GetValidatedNeftAsync(
            PostedVoucherPrintVM voucher, string branch)
        {
            var online = voucher.BankReferences.Where(b => b.BankMode == "O").ToList();
            if (online.Count == 0 && !voucher.Transactions.Any(t => t.Status == "NEFT")) return (null, null);

            var statement = await _disbursementHandler.GetNeftStatementAsync(voucher.Voc_Id, branch);
            if (statement == null) return (null, "This voucher has no saved NEFT statement.");

            var posted = online.Select(b => Math.Round((decimal)b.Amount, 2));
            var instructions = statement.Payments.Select(p => p.Amount);
            var bankCredit = voucher.Transactions.Where(t => t.Status == "NEFT").Sum(t => (decimal)t.Voc_Rpt);
            if (online.Count == 0 || !posted.SequenceEqual(instructions) || Math.Round(bankCredit, 2) != instructions.Sum()
                || online.Any(b => b.ChequeNo != statement.Reference || b.ChequeDate?.Date != statement.ValueDate)
                || (statement.TnscCoveringRows is { } rows && rows.Sum(r => r.NetAmount) != instructions.Sum()))
                return (null, "The NEFT statement needs review because it differs from the posted bank entries.");

            return (statement, null);
        }

        // ----- context helpers -----

        private EcsUserContextVM UserContext()
        {
            var u = this.GetUserInfoDto();
            return new EcsUserContextVM
            {
                UsrId = u.UserId,
                YrId = u.YrId,
                BrCode = u.BrCode ?? "",
                CurrentDate = u.CurrentDate == DateTime.MinValue ? DateTime.Today : u.CurrentDate,
                YrBeginningDate = u.YrBeginningDate,
                YrEndDate = u.YrEndDate
            };
        }

        /// <summary>The business day from the caller's claims.</summary>
        private DateTime BusinessDay() => UserContext().CurrentDate;

        /// <summary>Server-side ECS gate: resolves Gen_Bank_Name.Bank_Type the same way api/Auth/me does.</summary>
        private async Task<bool> IsEcsAsync(string brCode) =>
            await GetInstitutionAsync(brCode) == InstitutionType.ECS;

        private async Task<InstitutionType> GetInstitutionAsync(string brCode)
        {
            if (string.IsNullOrEmpty(brCode)) return InstitutionType.Unknown;
            try
            {
                var society = await _generalHandler.GetSocietyData(brCode);
                return (society?.Bank_Type ?? 0).ToInstitutionType();
            }
            catch
            {
                return InstitutionType.Unknown;
            }
        }

        private ObjectResult NotEcs() =>
            StatusCode(StatusCodes.Status403Forbidden,
                new SanctionSaveResultVM { Success = false, Message = "ECS Loan Sanction is available only to ECS societies." });

        /// <summary>
        /// Logs an unexpected write failure and returns its message as JSON, so the page shows the cause
        /// instead of a bare "Request failed (500)".
        /// </summary>
        private ObjectResult ServerError(Exception ex)
        {
            if (ex is EcsShareCapitalException)
                return BadRequest(new SanctionSaveResultVM { Message = ex.Message });
            if (ex.GetBaseException() is Npgsql.PostgresException { SqlState: "42P01" or "42703" })
                return StatusCode(503, new SanctionSaveResultVM { Message = "Share-capital schema is unavailable. Apply 38-sharecapital-on-ecs-loans.sql to this database and reload." });
            Console.WriteLine(ex);
            return StatusCode(StatusCodes.Status500InternalServerError,
                new SanctionSaveResultVM { Success = false, Message = ex.Message });
        }

        // ----- lookups -----

        /// <summary>
        /// Schemes with Loan_Type 1 (Thrift &amp; Credit loans; surety, education, draught, etc. differ by
        /// Scheme_Id) that the ECS policy allows.
        /// </summary>
        [HttpGet]
        [Route("GetEcsLoanSchemes/{brCode}")]
        [Route("GetSuretyLoanSchemes/{brCode}")] // alias kept for the old page URL
        public async Task<ActionResult<List<DropdownItem>>> GetEcsLoanSchemes(string brCode)
        {
            if (!await IsEcsAsync(brCode)) return NotEcs();
            return Ok(await _sanctionHandler.GetEcsSchemesAsync(brCode));
        }

        [HttpGet]
        [Route("GetSuretyLoanMember/{memberNo}/{brCode}")]
        public async Task<ActionResult<SuretyLoanSanctionDataVM>> GetSuretyLoanMember(string memberNo, string brCode)
        {
            var ctx = UserContext();
            if (brCode != ctx.BrCode || !await IsEcsAsync(ctx.BrCode)) return NotEcs();
            return Ok(await _sanctionHandler.GetMemberAsync(memberNo, ctx.CurrentDate, ctx.BrCode));
        }

        [HttpGet("SearchMembers")]
        public async Task<ActionResult<List<SanctionMemberMatch>>> SearchMembers([FromQuery] string term, [FromQuery] decimal? suretyFor = null)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            if (string.IsNullOrWhiteSpace(term)) return BadRequest();
            return Ok(await _sanctionHandler.SearchMembersAsync(term.Trim(), ctx.BrCode, suretyFor));
        }

        [HttpGet("SelectedMember/{memId:decimal}")]
        public async Task<ActionResult<SuretyLoanSanctionDataVM>> SelectedMember(decimal memId)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            return Ok(await _sanctionHandler.GetSelectedMemberAsync(memId, ctx.CurrentDate, ctx.BrCode));
        }

        [Authorize(Roles = "Admin,Maker,Checker")]
        [HttpPost("AssignSurety/{memId:decimal}/{suretyId:decimal}")]
        public async Task<ActionResult<SuretyLoanSanctionDataVM>> AssignSurety(decimal memId, decimal suretyId)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            if (memId <= 0 || suretyId <= 0 || memId == suretyId)
                return BadRequest(new SanctionSaveResultVM { Message = "Select a different member as surety." });
            return Ok(await _sanctionHandler.AssignMissingSuretyAsync(memId, suretyId, ctx.CurrentDate, ctx.BrCode));
        }

        /// <summary>Records a missing date of birth in mem_master; returns the member with service recomputed.</summary>
        [HttpPost]
        [Route("UpdateMemberDob")]
        public async Task<ActionResult<SuretyLoanSanctionDataVM>> UpdateMemberDob([FromBody] EcsMemberDobVM vm)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            return Ok(await _sanctionHandler.UpdateMemberDobAsync(vm, ctx.CurrentDate, ctx.BrCode));
        }

        /// <summary>Optional "Fetch from payroll" prefill of the pay details.</summary>
        [HttpGet]
        [Route("GetPayDetails/{memId:decimal}/{brCode}")]
        public async Task<ActionResult<EcsPayDetailsVM>> GetPayDetails(decimal memId, string brCode)
            => Ok(await _sanctionHandler.GetPayDetailsAsync(memId, brCode));

        [HttpGet]
        [Route("GetSchemeDefaults/{schemeId:long}/{memId:decimal}/{excludeSanctionId:decimal}/{brCode}")]
        public async Task<ActionResult<SuretyLoanSchemeDefaultsVM>> GetSchemeDefaults(long schemeId, decimal memId,
            decimal excludeSanctionId, string brCode)
            => Ok(await _sanctionHandler.GetSchemeDefaultsAsync(schemeId, memId, excludeSanctionId, BusinessDay(), brCode));

        [HttpGet]
        [Route("GetSuretyDetails/{schemeId:long}/{suretyMemId:decimal}/{brCode}")]
        public async Task<ActionResult<EcsSuretyDetailsVM>> GetSuretyDetails(long schemeId, decimal suretyMemId, string brCode)
            => Ok(await _sanctionHandler.GetSuretyDetailsAsync(schemeId, suretyMemId, BusinessDay(), brCode));

        /// <summary>Ledger dropdown for manual deductions — excludes cash and bank ledgers.</summary>
        [HttpGet]
        [Route("GetLedgers/{brCode}")]
        public async Task<ActionResult<List<DropdownItem>>> GetLedgers(string brCode)
        {
            var items = await _finLedgerHandler.GetLedgerItemsExceptBankLedgersAsyn(brCode);
            return Ok(items ?? new List<DropdownItem>());
        }

        [HttpPost]
        [Route("GetRecoverables")]
        public async Task<ActionResult<EcsRecoverablesVM>> GetRecoverables([FromBody] EcsRecoverablesRequestVM req)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            return Ok(await _sanctionHandler.GetRecoverablesAsync(req, ctx.CurrentDate, ctx.BrCode));
        }

        [HttpGet]
        [Route("ResolveDeductionStatus/{ledId:decimal}/{brCode}")]
        public async Task<ActionResult<DeductableLoanRowVM>> ResolveDeductionStatus(decimal ledId, string brCode)
            => Ok(await _sanctionHandler.ResolveDeductionAsync(ledId, brCode));

        [HttpPost]
        [Route("CalculateEligibility")]
        public async Task<ActionResult<LoanEligibilityResultVM>> CalculateEligibility([FromBody] LoanEligibilityInputVM input)
            => Ok(await _sanctionHandler.CalculateEligibilityAsync(input));

        // ----- writes (claims context, ECS gate) -----

        /// <summary>Create (LoanSanction_Id = 0) or modify a sanction.</summary>
        [HttpPost]
        [Route("SaveSanction")]
        public async Task<ActionResult<SanctionSaveResultVM>> SaveSanction([FromBody] SuretyLoanSanctionSaveVM vm)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            try
            {
                var result = await _sanctionHandler.SaveAsync(vm, ctx);
                return result.Success ? Ok(result) : BadRequest(result);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        [HttpPost]
        [Route("DeleteSanction/{sanctionId:decimal}")]
        public async Task<ActionResult<SanctionSaveResultVM>> DeleteSanction(decimal sanctionId)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            try
            {
                var result = await _sanctionHandler.DeleteAsync(sanctionId, ctx);
                return result.Success ? Ok(result) : BadRequest(result);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        // ----- disbursement (spec 10) -----

        [HttpGet("DisbursementHistory")]
        [Authorize(Roles = DisbursementRoles)]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<EcsDisbursementHistoryPageVM>> DisbursementHistory(
            string? search, DateOnly? from, DateOnly? to, int page = 1)
        {
            var branch = UserContext().BrCode;
            if (!await IsEcsAsync(branch)) return Forbid();
            if (from > to) return BadRequest("The start date must be on or before the end date.");
            if (page < 1 || page > int.MaxValue / EcsDisbursementHistoryPageVM.PageSize)
                return BadRequest("Invalid page number.");
            return Ok(await _disbursementHandler.SearchPostedAsync(branch, search, from, to, page));
        }

        /// <summary>Bank ledgers (map_banks) of the caller's branch for the disbursement payment panel.</summary>
        [HttpGet]
        [Route("DisbursementBankLedgers")]
        [Authorize(Roles = DisbursementRoles)]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<ActionResult<List<EcsBankLedgerVM>>> DisbursementBankLedgers()
        {
            var brCode = UserContext().BrCode;
            if (!await IsEcsAsync(brCode)) return NotEcs();
            return Ok(await _disbursementHandler.GetBankLedgersAsync(brCode));
        }

        /// <summary>Builds and validates the disbursement voucher without saving anything.</summary>
        [HttpPost]
        [Route("DisbursementPreview")]
        [Authorize(Roles = DisbursementRoles)]
        public async Task<ActionResult<EcsDisbursementPreviewVM>> DisbursementPreview([FromBody] EcsDisbursementRequestVM request)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            try
            {
                return Ok(await _disbursementHandler.PreviewAsync(request, ctx));
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        /// <summary>Disburses the selected sanctions in one transaction (all or none).</summary>
        [HttpPost]
        [Route("Disburse")]
        [Authorize(Roles = DisbursementRoles)]
        public async Task<ActionResult<EcsDisbursementResultVM>> Disburse([FromBody] EcsDisbursementRequestVM request)
        {
            var ctx = UserContext();
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
            try
            {
                var result = await _disbursementHandler.DisburseAsync(request, ctx);
                return result.Success ? Ok(result) : BadRequest(result);
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        // ----- recovery (spec 11, acc 58) -----

        /// <summary>
        /// The member's ECS loans with dues as on the caller's business day, with interest / penal accrued
        /// to the day before. BrCode and the date come from claims. Writes nothing.
        /// </summary>
        [HttpGet]
        [Route("RecoveryLoans/{memId}")]
        public async Task<ActionResult<EcsLoanRecoveryPreviewVM>> RecoveryLoans(decimal memId)
        {
            var ctx = UserContext();
            var institution = await GetInstitutionAsync(ctx.BrCode);
            if (institution == InstitutionType.Unknown)
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Could not verify the branch's institution type.");
            if (institution != InstitutionType.ECS)
                return StatusCode(StatusCodes.Status403Forbidden, "ECS Loan Recovery is available only to ECS societies.");
            try
            {
                return Ok(await _recoveryHandler.GetRecoveryLoansAsync(memId, ctx));
            }
            catch (Exception ex)
            {
                return ServerError(ex);
            }
        }

        // ----- list / load / print -----

        [HttpPost]
        [Route("ListSanctions")]
        public async Task<ActionResult<List<EcsSanctionListItemVM>>> ListSanctions([FromBody] EcsSanctionListFilterVM filter)
        {
            var brCode = UserContext().BrCode;
            if (!await IsEcsAsync(brCode)) return NotEcs();
            return Ok(await _sanctionHandler.ListAsync(filter, brCode));
        }

        /// <summary>
        /// Loads a saved sanction (View / Modify, spec 09). The route keeps its brCode segment for
        /// compatibility, but the claims BrCode is used so another branch's sanction cannot be read.
        /// </summary>
        [HttpGet]
        [Route("GetSanction/{sanctionId:decimal}/{brCode}")]
        public async Task<ActionResult<EcsSanctionDetailVM>> GetSanction(decimal sanctionId, string brCode)
        {
            var claimsBrCode = UserContext().BrCode;
            if (!await IsEcsAsync(claimsBrCode)) return NotEcs();
            var detail = await _sanctionHandler.GetAsync(sanctionId, claimsBrCode);
            return detail == null ? NotFound() : Ok(detail);
        }

        /// <summary>
        /// Office Note data (spec 06 §9) shared by the on-page note and cross-platform PDF/Excel exports.
        /// Signatures come from the reports_master row when present; a missing row just leaves them blank.
        /// </summary>
        [HttpGet]
        [Route("OfficeNoteData/{sanctionId:decimal}")]
        public async Task<ActionResult<OfficeNoteVM>> OfficeNoteData(decimal sanctionId)
        {
            var brCode = UserContext().BrCode;
            if (!await IsEcsAsync(brCode)) return NotEcs();
            var note = await _sanctionHandler.GetOfficeNoteAsync(sanctionId, brCode);
            if (note == null) return NotFound("Sanction not found.");

            note.SocietyName = await _generalHandler.GetSocietyName(brCode);
            try
            {
                var report = await _reportsHandler.GetReportNameWithSignature(OfficeNoteReportName);
                note.FirstSignature = report?.FirstSignature;
                note.SecondSignature = report?.SecondSignature;
                note.ThirdSignature = report?.ThirdSignature;
            }
            catch
            {
                // No reports_master row: show the note without signature captions.
            }
            return Ok(note);
        }

        /// <summary>Download the saved Office Note with identical PDF and Excel calculation rows.</summary>
        [HttpGet("OfficeNoteExport/{sanctionId:decimal}")]
        public async Task<IActionResult> OfficeNoteExport(decimal sanctionId, [FromQuery] string format = "pdf")
        {
            if (format is not ("pdf" or "xlsx")) return BadRequest("Select PDF or Excel.");
            var result = await OfficeNoteData(sanctionId);
            if (result.Result is not OkObjectResult { Value: OfficeNoteVM note }) return result.Result!;
            var bytes = Infin8.Coapp.Reporting.EcsOfficeNoteExport.Write(format, note, UserContext().BrCode);
            return File(bytes, format == "pdf" ? "application/pdf" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"Office-Note-{sanctionId}.{format}");
        }

        /// <summary>Preserve the existing JSON/base64 PDF endpoint for existing clients.</summary>
        [HttpGet("OfficeNote/{sanctionId:decimal}")]
        public async Task<ActionResult<byte[]>> OfficeNote(decimal sanctionId)
        {
            var result = await OfficeNoteData(sanctionId);
            if (result.Result is not OkObjectResult { Value: OfficeNoteVM note }) return result.Result!;
            return Ok(Infin8.Coapp.Reporting.EcsOfficeNoteExport.Write("pdf", note, UserContext().BrCode));
        }
    }
}
