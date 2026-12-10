using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers; // ControllerExtensions.GetUserInfoDto
using Infin8.Coapp.Utility.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http.HttpResults;
using Infin8.Coapp.UI.Components;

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
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IResult> DisbursementVoucher(decimal vocId)
        {
            var branch = UserContext().BrCode;
            if (!await IsEcsAsync(branch)) return Results.Forbid();
            var voucher = await _disbursementHandler.GetPostedVoucherAsync(vocId, branch);
            if (voucher == null || voucher.Amount <= 0 || !voucher.HasReceipt || !voucher.HasPayment)
                return Results.Text("This posted disbursement voucher is unavailable.", statusCode: StatusCodes.Status404NotFound);
            var amount = Math.Round((decimal)voucher.Amount, 2);
            if (Math.Round(voucher.Total(true), 2) != amount || Math.Round(voucher.Total(false), 2) != amount)
                return Results.Text("The posted voucher totals need review before printing.", statusCode: StatusCodes.Status409Conflict);
            return new RazorComponentResult<PostedVoucherPrint>(new
            {
                Voucher = voucher, SocietyName = await _generalHandler.GetSocietyName(branch)
            });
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
        private async Task<bool> IsEcsAsync(string brCode)
        {
            if (string.IsNullOrEmpty(brCode)) return false;
            try
            {
                var society = await _generalHandler.GetSocietyData(brCode);
                return (society?.Bank_Type ?? 0).ToInstitutionType() == InstitutionType.ECS;
            }
            catch
            {
                return false;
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

        /// <summary>Bank ledgers (map_banks) of the caller's branch for the disbursement payment panel.</summary>
        [HttpGet]
        [Route("DisbursementBankLedgers")]
        public async Task<ActionResult<List<EcsBankLedgerVM>>> DisbursementBankLedgers()
        {
            var brCode = UserContext().BrCode;
            if (!await IsEcsAsync(brCode)) return NotEcs();
            return Ok(await _disbursementHandler.GetBankLedgersAsync(brCode));
        }

        /// <summary>Builds and validates the disbursement voucher without saving anything.</summary>
        [HttpPost]
        [Route("DisbursementPreview")]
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
            if (!await IsEcsAsync(ctx.BrCode)) return NotEcs();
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
        /// Office Note data (spec 06 §9) for the on-page HTML note. Works on any host, unlike the PDF below.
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

        /// <summary>Office Note PDF (spec 06 §9), returned as bytes (base64 in JSON) like the other report endpoints.</summary>
        [HttpGet]
        [Route("OfficeNote/{sanctionId:decimal}")]
        public async Task<ActionResult<byte[]>> OfficeNote(decimal sanctionId)
        {
            var brCode = UserContext().BrCode;

            Infin8.Coapp.Models.Reports_Master report;
            try
            {
                report = await _reportsHandler.GetReportNameWithSignature(OfficeNoteReportName);
            }
            catch
            {
                return NotFound($"No '{OfficeNoteReportName}' row in reports_master. Add it to enable printing.");
            }

            var path = Path.Combine(_webHostEnvironment.ContentRootPath, "Reports", report.ReportFileName ?? "OfficeNote.rdlc");
            if (!System.IO.File.Exists(path)) return NotFound($"Report file {report.ReportFileName} not found.");

            var parameters = new Dictionary<string, string>
            {
                { "paramSocietyName", await _generalHandler.GetSocietyName(brCode) ?? "" },
                { "ParamFirstSignature", report.FirstSignature ?? "" },
                { "ParamSecondSignature", report.SecondSignature ?? "" },
                { "ParamThirdSignature", report.ThirdSignature ?? "" },
            };

            byte[]? pdf;
            using (var stream = System.IO.File.OpenRead(path))
                pdf = await _sanctionHandler.GetOfficeNotePdfAsync(sanctionId, brCode, stream, parameters);
            if (pdf == null) return NotFound("Sanction not found.");
            // MicrosoftReport swallows render exceptions and returns an empty array. The usual cause is a
            // non-Windows host: ReportViewerCore's PDF renderer needs GDI+/Uniscribe (Windows only).
            if (pdf.Length == 0)
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "The PDF could not be rendered on this server. RDLC PDF reports need a Windows host; " +
                    "see the server console for the error.");
            return Ok(pdf);
        }
    }
}
