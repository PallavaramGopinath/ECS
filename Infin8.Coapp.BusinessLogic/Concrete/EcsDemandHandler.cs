using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Utility.Enums;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>
    /// ECS Demand Calculation (spec 12). The rules live in the pure <see cref="EcsDemandCalculator"/>; this class
    /// loads the inputs, applies the guards (§7) and writes mem_demand_* (calculate) or the ledgers (post).
    /// </summary>
    public partial class EcsDemandHandler : IEcsDemandHandler
    {
        private const double Tolerance = 0.005;
        private static readonly DateTime NoDate = new(1900, 1, 1);

        readonly IUnitOfWork _unitOfWork;

        public EcsDemandHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        // =====================================================================
        // State / preview
        // =====================================================================

        public async Task<List<EcsDemandMasterVM>> GetReportHistoryAsync(EcsUserContextVM ctx)
        {
            var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(ctx.BrCode,1000);
            if (await AutomaticAsync(ctx.BrCode,ctx.CurrentDate))
            {
                var ids=await _unitOfWork.FinalDemand.ScheduledAsync(ctx.BrCode,ctx.YrId);
                masters=masters.Where(m=>m.Yr_Id==ctx.YrId || ids.Contains(m.Demand_Id)).ToList();
            }
            else masters=masters.Where(m=>m.Yr_Id==ctx.YrId).ToList();
            var totals = await _unitOfWork.EcsDemand.GetTotalsAsync(masters.Select(m => m.Demand_Id), ctx.BrCode);
            return masters.Select(m => ToMasterVM(m, totals)).ToList();
        }

        public async Task<EcsDemandStateVM> GetStateAsync(EcsUserContextVM ctx)
        {
            var state = new EcsDemandStateVM { BusinessDay = ctx.CurrentDate.Date };
            var dayError = await CheckBusinessDayAsync(ctx);
            state.IsOpenBusinessDay = dayError == null;
            state.Message = dayError;

            var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(ctx.BrCode, 12);
            var totals = await _unitOfWork.EcsDemand.GetTotalsAsync(masters.Select(m => m.Demand_Id), ctx.BrCode);
            state.History = masters.Select(m => ToMasterVM(m, totals)).ToList();

            var latest = masters.FirstOrDefault();
            state.AutomaticPosting = true;
            state.NextDueDate = await AutomaticAsync(ctx.BrCode,ctx.CurrentDate)
                ? (await _unitOfWork.FinalDemand.PeriodAsync(ctx.BrCode,ctx.CurrentDate,false)).Due
                : NextDueDate(latest,ctx.CurrentDate);

            if (latest != null)
            {
                state.Current = state.History[0];
                state.CurrentSummary = await GetSavedSummaryAsync(latest.Demand_Id, ctx.BrCode, withMembers: false);
            }

            var blockers = await CalculateBlockersAsync(state.NextDueDate, ctx.BrCode, masters);
            state.CanCalculate = blockers.Count == 0 && state.IsOpenBusinessDay;
            state.CalculateBlockedReason = dayError ?? blockers.FirstOrDefault();
            return state;
        }

        public async Task<EcsDemandSummaryVM> PreviewAsync(DateTime dueDate, EcsUserContextVM ctx)
        {
            var due = dueDate.Date;
            if (await AutomaticAsync(ctx.BrCode,ctx.CurrentDate) &&
                (await _unitOfWork.FinalDemand.PeriodAsync(ctx.BrCode,ctx.CurrentDate,false)).Due != due)
                throw new InvalidOperationException("Use the next scheduled period for the preliminary calculation.");
            var build = await CalculateAsync(due, ctx.CurrentDate, ctx.UsrId, ctx.YrId, ctx.BrCode);
            var officeNames = await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(ctx.BrCode);
            var summary = Summarise(build.Lines, build.Members, build.Labels, officeNames, withMembers: true);
            summary.DueDate = due;
            summary.CalculationDate = ctx.CurrentDate.Date;

            var dayError = await CheckBusinessDayAsync(ctx);
            if (dayError != null) summary.Messages.Add(dayError);
            var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(ctx.BrCode, 1000);
            summary.Messages.AddRange(await CalculateBlockersAsync(due, ctx.BrCode, masters));
            if (!NextMonth(due, ctx.CurrentDate)) summary.Messages.Add("Select a due date in the next month.");
            if (build.Lines.Count == 0) summary.Messages.Add("Nothing to demand for this due date.");
            summary.Warnings.AddRange(build.Warnings);
            if (due <= ctx.CurrentDate.Date)
                summary.Warnings.Add($"The due date is not after the business day ({ctx.CurrentDate:dd-MM-yyyy}).");
            summary.CanSave = summary.Messages.Count == 0;
            return summary;
        }

        public Task<EcsDemandSummaryVM?> GetSavedSummaryAsync(decimal demandId, string brCode) =>
            GetSavedSummaryAsync(demandId, brCode, withMembers: true);

        private async Task<EcsDemandSummaryVM?> GetSavedSummaryAsync(decimal demandId, string brCode, bool withMembers)
        {
            var master = (await _unitOfWork.EcsDemand.GetLiveMastersAsync(brCode, 1000)).FirstOrDefault(m => m.Demand_Id == demandId);
            if (master == null) return null;
            var lines = await _unitOfWork.EcsDemand.GetLinesAsync(demandId, brCode, forUpdate: false);
            var members = (await _unitOfWork.EcsDemand.GetReportMembersAsync(lines.Select(l => l.Mem_Id), brCode)).ToDictionary(m => m.MemId);
            var labels = withMembers ? await _unitOfWork.EcsDemand.GetAccountLabelsAsync(lines, brCode) : new();

            var officeNames = await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(brCode);
            var summary = Summarise(lines, members, labels, officeNames, withMembers);
            if (withMembers)
            {
                var details = await _unitOfWork.EcsDemand.GetReportLoanDetailsAsync(
                    lines.Where(l => l.Demand_Type == "L").Select(l => l.Loan_Id), brCode);
                var loanDetails = details.ToDictionary(l => l.LoanId);
                var rates = details.ToDictionary(l => l.LoanId, l => l.Roi);
                var effectiveRates = await _unitOfWork.EcsDemand.GetRoiRowsAsync(
                    rates.Keys, brCode, master.DemandDate ?? DateTime.MaxValue);
                foreach (var group in effectiveRates.GroupBy(r => r.Loan_Id))
                    rates[group.Key] = group.OrderBy(r => r.Roi_Wef).Last().Roi;
                foreach (var member in summary.Members)
                    foreach (var line in member.Lines.Where(l => l.Type == "L"))
                    {
                        if (rates.TryGetValue(line.AccountId, out var roi)) line.LoanRoi = roi;
                        if (loanDetails.TryGetValue(line.AccountId, out var detail)) line.LedgerName = detail.SchemeName;
                    }
            }
            summary.DemandId = demandId;
            summary.DueDate = master.DemandDate?.Date ?? DateTime.MinValue;
            summary.CalculationDate = master.DemandCalculationDate?.Date ?? DateTime.MinValue;
            return summary;
        }

        // =====================================================================
        // Save calculation
        // =====================================================================

        public async Task<EcsDemandResultVM> SaveCalculationAsync(DateTime dueDate, EcsUserContextVM ctx)
        {
            var due = dueDate.Date;
            if (!NextMonth(due, ctx.CurrentDate)) return Fail("Select a due date in the next month.");
            var guard = await CommonGuardsAsync(ctx);
            if (guard != null) return Fail(guard);

            _unitOfWork.BeginTransaction();
            try
            {
                await _unitOfWork.MemberDepositPayment.LockAsync(ctx.BrCode);
                if (await CheckBusinessDayAsync(ctx) is string changed) throw new InvalidOperationException(changed);

                var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(ctx.BrCode, 1000);
                var blockers = await CalculateBlockersAsync(due, ctx.BrCode, masters);
                if (blockers.Count > 0)
                {
                    _unitOfWork.RollBack();
                    return Fail("The demand cannot be calculated.", blockers);
                }

                var demandId = await AddCalculationAsync(due, ctx.CurrentDate.Date, ctx.UsrId, ctx.YrId, ctx.BrCode);
                if (demandId == null)
                {
                    _unitOfWork.RollBack();
                    return Fail("Nothing to demand for this due date.");
                }

                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
                return new EcsDemandResultVM
                {
                    Success = true,
                    DemandId = demandId.Value,
                    Message = $"Demand for {due:dd-MM-yyyy} calculated and saved."
                };
            }
            catch (Exception ex)
            {
                _unitOfWork.RollBack();
                throw Wrap(ex, "Nothing was saved.");
            }
        }

        /// <summary>Calculates and adds master, lines and status rows to the change tracker. Null when no line.</summary>
        private async Task<decimal?> AddCalculationAsync(DateTime due, DateTime calcDate, decimal usrId, decimal yrId, string brCode)
        {
            bool automatic = await AutomaticAsync(brCode,calcDate);
            if (automatic && (await _unitOfWork.FinalDemand.PeriodAsync(brCode,calcDate,false)).Due != due)
                throw new InvalidOperationException("The scheduled demand date changed.");
            var build = await CalculateAsync(due,calcDate,usrId,yrId,brCode);
            if (build.Lines.Count == 0) return null;
            var master = await PersistAsync(build,due,calcDate,usrId,yrId,brCode,automatic ? "preliminary" : null,null);
            return master.Demand_Id;
        }

        private async Task<Mem_Demand_Master> PersistAsync(Build build,DateTime due,DateTime calcDate,
            decimal usrId,decimal yrId,string brCode,string? origin,decimal? replaces)
        {
            var alloc = await _unitOfWork.EcsDemand.CreateIdAllocatorAsync(brCode);
            var zero = alloc.ZeroId;
            var master = new Mem_Demand_Master
            {
                Demand_Id = alloc.NextDemandId(),
                DemandDate = due,
                DemandCalculationDate = calcDate.Date,
                NextDemandDate = EcsDemandCalculator.NextDemandDate(due),
                IsDemandUpdated = false,
                IsRecoveryAppropriated = false,
                IsRecoveryUpdated = false,
                RecoveryUpdatedVoc_Id = zero,
                DemandMaster_Delete = false,
                Usr_Id = usrId,
                Yr_Id = yrId,
                BrCode = brCode,
                Voc_Status = "V"
            };

            if (origin != null)
            {
                master.Ecs41_Origin=origin;
                master.Ecs41_Version=await _unitOfWork.FinalDemand.VersionAsync(brCode,due);
                master.Ecs41_Changed_By=usrId;
                master.Ecs41_Changed_At=DateTime.SpecifyKind(DateTime.UtcNow,DateTimeKind.Unspecified);
                master.Ecs41_Replaces=replaces;
                master.Ecs41_Reason=origin=="final" ? "Month-end close" : "Preliminary calculation";
            }
            foreach (var line in build.Lines)
            {
                line.Ecs41_Version=master.Ecs41_Version;
                if (origin!=null && line.Demand_Type=="S") line.Ecs41_Debtor_Total=Money(line.Debtor_Total);
                line.Id = alloc.NextLineId();
                line.Demand_Id = master.Demand_Id;
            }

            var offices = build.Lines.Select(l => build.Members.TryGetValue(l.Mem_Id, out var m) ? m.OfficeId : zero)
                                     .Distinct().OrderBy(o => o).ToList();
            Dictionary<decimal,string> names=[];
            if (origin!=null)
            {
                names=await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(brCode);
                foreach(var office in offices)
                    if (!names.ContainsKey(office)) throw new InvalidOperationException($"Missing or ambiguous pay office {office}.");
            }
            var statuses = offices.Select(o => new Mem_Demand_Status
            {
                Id = alloc.NextStatusId(),
                Ecs41_Version=master.Ecs41_Version,
                Demand_Id = master.Demand_Id,
                Office_Id = o,
                Is_Appropriated = false,
                Is_Recovery_Saved = false,
                is_Active = true,
                Voc_Id = zero,
                Usr_Id = usrId,
                Yr_Id = yrId,
                BrCode = brCode
            }).ToList();

            if (origin == null) await _unitOfWork.EcsDemand.AddCalculationAsync(master,build.Lines,statuses);
            else
            {
                // The 41a detail trigger reads the parent version immediately.
                _unitOfWork.FinalDemand.Stage(new[] { master });
                await _unitOfWork.CompleteAsync();
                _unitOfWork.FinalDemand.Stage(build.Lines);
                _unitOfWork.FinalDemand.Stage(statuses);
                await _unitOfWork.CompleteAsync();
                if (origin=="preliminary")
                {
                    // The snapshot FK guard needs the versioned office first. SaveCalculation owns the commit.
                    var society=await _unitOfWork.General.GetSocietyData(brCode);
                    var generated=DateTime.SpecifyKind(DateTime.UtcNow,DateTimeKind.Unspecified);
                    var copies=build.Lines.GroupBy(l=>build.Members[l.Mem_Id].OfficeId)
                        .Select(g=>EcsSalaryList.Create(master,g.Key,names[g.Key],society.Bank_Name??brCode,
                            generated,g.ToList(),build.Members,build.SalaryEstimates)).ToList();
                    if (copies.Count!=statuses.Count || copies.Sum(c=>c.Total+c.Excluded)!=Totals(build.Lines).Gross)
                        throw new InvalidOperationException("The salary lists do not reconcile to the saved calculation.");
                    _unitOfWork.FinalDemand.Stage(copies);
                }
            }
            return master;
        }

        // =====================================================================
        // Post
        // =====================================================================

        private const string PostingRule = "Month-end Day End posts demand. Manual posting and reversals are disabled.";

        public Task<EcsDemandResultVM> PostAsync(decimal demandId, EcsUserContextVM ctx) =>
            Task.FromResult(Fail(PostingRule));

        // =====================================================================
        // Delete
        // =====================================================================

        public async Task<EcsDemandResultVM> DeleteCalculationAsync(decimal demandId, EcsUserContextVM ctx)
        {
            var guard = await CommonGuardsAsync(ctx);
            if (guard != null) return Fail(guard);

            _unitOfWork.BeginTransaction();
            try
            {
                await _unitOfWork.MemberDepositPayment.LockAsync(ctx.BrCode);
                if (await CheckBusinessDayAsync(ctx) is string changed) throw new InvalidOperationException(changed);

                var master = await _unitOfWork.EcsDemand.GetMasterForUpdateAsync(demandId, ctx.BrCode);
                if (master == null)
                {
                    _unitOfWork.RollBack();
                    return Fail("The demand no longer exists.");
                }
                if (master.IsDemandUpdated || master.Ecs41_Origin=="final" ||
                    await AutomaticAsync(ctx.BrCode,ctx.CurrentDate) && master.Ecs41_Origin!="preliminary")
                {
                    _unitOfWork.RollBack();
                    return Fail("Only an unposted calculation can be deleted.");
                }

                master.DemandMaster_Delete = true;
                foreach (var l in await _unitOfWork.EcsDemand.GetLinesAsync(demandId, ctx.BrCode, forUpdate: true)) l.Is_Active = false;
                foreach (var s in await _unitOfWork.EcsDemand.GetStatusRowsForUpdateAsync(demandId, ctx.BrCode)) s.is_Active = false;

                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
                return new EcsDemandResultVM
                {
                    Success = true,
                    DemandId = demandId,
                    Message = $"Calculation for {master.DemandDate:dd-MM-yyyy} deleted."
                };
            }
            catch (Exception ex)
            {
                _unitOfWork.RollBack();
                throw Wrap(ex, "Nothing was deleted.");
            }
        }

        public Task<EcsDemandResultVM> DeletePostedAsync(decimal demandId, EcsUserContextVM ctx) =>
            Task.FromResult(Fail(PostingRule));

        // =====================================================================
        // Stop demand
        // =====================================================================

        public async Task<EcsStopDemandListVM> GetStopListAsync(DateTime dueDate, string brCode)
        {
            var due = dueDate.Date;
            var rows = await _unitOfWork.EcsDemand.GetStopRowsAsync(due, brCode);
            var officeNames = await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(brCode);
            var locked = await StopListLockAsync(due, brCode);
            return new EcsStopDemandListVM
            {
                DueDate = due,
                LockedReason = locked,
                IsLocked = locked != null,
                Members = rows.Select(r => new EcsStopDemandMemberVM
                {
                    Id = r.Id,
                    MemId = r.MemId,
                    MemberNo = r.MemberNo,
                    MemberName = r.MemberName,
                    OfficeId = r.OfficeId,
                    OfficeName = officeNames.TryGetValue(r.OfficeId, out var n) ? n : r.OfficeId == 0 ? "—" : $"Office {r.OfficeId}",
                    IsInactive = r.MemberStatus == 2
                }).ToList()
            };
        }

        public async Task<EcsDemandMemberVM?> PreviewStopAsync(string memberNo, DateTime dueDate, EcsUserContextVM ctx)
        {
            var member = await _unitOfWork.EcsDemand.FindMemberAsync(memberNo, ctx.BrCode);
            if (member == null) return null;

            var build = await CalculateAsync(dueDate.Date, ctx.CurrentDate, ctx.UsrId, ctx.YrId, ctx.BrCode, member);
            var offices = await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(ctx.BrCode);
            return new EcsDemandMemberVM
            {
                MemId = member.MemId,
                MemberNo = member.MemberNo,
                MemberName = member.MemberName,
                OfficeId = member.OfficeId,
                OfficeName = offices.GetValueOrDefault(member.OfficeId),
                Stopped = EcsDemandCalculator.IsStopped(member.MemberStatus, build.StopEntries.Contains(member.MemId)),
                Total = EcsDemandCalculator.R2(build.Lines.Sum(l => l.Total_Demand)),
                Lines = build.Lines.Select(l => ToLineVM(l, build.Labels)).ToList()
            };
        }

        public Task<EcsDemandResultVM> AddStopAsync(EcsStopDemandRequestVM request, EcsUserContextVM ctx) =>
            ChangeStopAsync(ctx,()=>AddStopCoreAsync(request,ctx));

        private async Task<EcsDemandResultVM> AddStopCoreAsync(EcsStopDemandRequestVM request, EcsUserContextVM ctx)
        {
            var due = request.DueDate.Date;
            var guard = await CommonGuardsAsync(ctx) ?? await StopListLockAsync(due, ctx.BrCode);
            if (guard != null) return Fail(guard);
            if (string.IsNullOrWhiteSpace(request.MemberNo)) return Fail("Enter the member no.");

            var member = await _unitOfWork.EcsDemand.FindMemberAsync(request.MemberNo, ctx.BrCode);
            if (member == null) return Fail($"No open member {request.MemberNo.Trim()} in this branch.");
            if ((await _unitOfWork.EcsDemand.GetActiveStopRowsForUpdateAsync(member.MemId, due, ctx.BrCode)).Count > 0)
                return Fail($"Member {member.MemberNo} is already stopped for {due:dd-MM-yyyy}.");

            await _unitOfWork.EcsDemand.AddStopRowAsync(new Mem_Demand_Stop
            {
                Mem_Id = member.MemId,
                Demand_Date = DateOnly.FromDateTime(due),
                Is_Active = true,
                Voc_Id = decimal.TryParse(ctx.BrCode + "0000000", out var z) ? z : 0,
                Usr_Id = ctx.UsrId,
                Yr_Id = ctx.YrId,
                BrCode = ctx.BrCode
            });
            await _unitOfWork.CompleteAsync();

            var note = member.MemberStatus == 2 ? " (the member is inactive, so the demand was stopped anyway)" : "";
            return new EcsDemandResultVM
            {
                Success = true,
                Message = $"Demand stopped for member {member.MemberNo} {member.MemberName} for {due:dd-MM-yyyy}{note}."
            };
        }

        public Task<EcsDemandResultVM> RemoveStopAsync(decimal stopId, EcsUserContextVM ctx) =>
            ChangeStopAsync(ctx,()=>RemoveStopCoreAsync(stopId,ctx));

        private async Task<EcsDemandResultVM> RemoveStopCoreAsync(decimal stopId, EcsUserContextVM ctx)
        {
            var guard = await CommonGuardsAsync(ctx);
            if (guard != null) return Fail(guard);

            var row = await _unitOfWork.EcsDemand.GetStopRowForUpdateAsync(stopId, ctx.BrCode);
            if (row == null || !row.Is_Active) return Fail("The stop entry no longer exists.");
            var due = row.Demand_Date.ToDateTime(TimeOnly.MinValue);
            var locked = await StopListLockAsync(due, ctx.BrCode);
            if (locked != null) return Fail(locked);

            // Legacy data can hold several active rows for one member and date; clear them all.
            foreach (var r in await _unitOfWork.EcsDemand.GetActiveStopRowsForUpdateAsync(row.Mem_Id, due, ctx.BrCode))
                r.Is_Active = false;
            await _unitOfWork.CompleteAsync();
            return new EcsDemandResultVM { Success = true, Message = $"Stop removed for {due:dd-MM-yyyy}." };
        }

        /// <summary>A due date whose demand is already calculated cannot have its stop list changed.</summary>
        private async Task<string?> StopListLockAsync(DateTime due, string brCode)
        {
            var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(brCode, 1000);
            var m = masters.FirstOrDefault(x => x.DemandDate?.Date == due.Date);
            if (m == null) return null;
            return m.IsDemandUpdated
                ? $"The demand for {due:dd-MM-yyyy} is already posted, so its stop list cannot change."
                : $"The demand for {due:dd-MM-yyyy} is already calculated. Delete the calculation to change its stop list.";
        }

        // =====================================================================
        // Delete demand for expired members (TSIS frmLoanDemandDeleteForExpiredMembers)
        // =====================================================================

        public async Task<EcsExpiredMemberVM?> GetExpiredMemberAsync(string memberNo, string brCode)
        {
            if (string.IsNullOrWhiteSpace(memberNo)) return null;
            var m = await _unitOfWork.EcsDemand.FindAnyMemberAsync(memberNo, brCode);
            if (m == null) return null;
            var vm = new EcsExpiredMemberVM
            {
                MemId = m.MemId,
                MemberNo = m.MemberNo,
                MemberName = m.MemberName,
                ExpiredDate = m.ExpiredDate?.Date,
                Message = ExpiredMemberProblem(m)
            };
            if (vm.Message == null)
                vm.Loans = (await _unitOfWork.EcsDemand.GetMemberLoansAsync(m.MemId, brCode)).Select(l => new EcsExpiredLoanVM
                {
                    LoanId = l.LoanId,
                    LoanNo = l.LoanNo,
                    SchemeName = l.SchemeName,
                    IsClosed = l.IsClosed
                }).ToList();
            return vm;
        }

        public async Task<EcsExpiredLoanRowsVM?> GetExpiredLoanRowsAsync(decimal loanId, string brCode)
        {
            var m = await _unitOfWork.EcsDemand.GetMemberOfLoanAsync(loanId, brCode);
            if (m == null || ExpiredMemberProblem(m) != null) return null;
            var expiry = m.ExpiredDate!.Value.Date;

            var rows = await _unitOfWork.EcsDemand.GetExpiredWindowRowsAsync(loanId, expiry, brCode);
            var deleted = await _unitOfWork.EcsDemand.GetExpiredDeletedRowsAsync(loanId, brCode);
            var vm = new EcsExpiredLoanRowsVM { LoanId = loanId, ExpiredDate = expiry };
            foreach (var t in rows) vm.Rows.Add(ToExpiredVM(t, PostingRule));
            foreach (var t in deleted) vm.Deleted.Add(ToExpiredVM(t, PostingRule));
            return vm;
        }

        public Task<EcsDemandResultVM> DeleteExpiredDemandRowAsync(decimal trnId, EcsUserContextVM ctx) =>
            Task.FromResult(Fail(PostingRule));

        public Task<EcsDemandResultVM> RevokeExpiredDeletionAsync(decimal trnId, EcsUserContextVM ctx) =>
            Task.FromResult(Fail(PostingRule));

        private static string? ExpiredMemberProblem(EcsDemandMemberRow m) =>
            m.IsExpired && m.ExpiredDate.HasValue
                ? null
                : $"Member {m.MemberNo} is not marked as expired with an expiry date. Record the expiry on the member first.";

        private static EcsExpiredLoanTrnVM ToExpiredVM(Loan_Trn t, string? reason) => new()
        {
            TrnId = t.Trn_Id,
            Status = t.Trn_Status,
            TrnDate = t.Trn_Date,
            Disb = t.Disb_Amt,
            PrlDem = t.Prl_Dem,
            IntCalc = t.IntCalc_Amt,
            IntCalcDate = t.IntCalc_Date,
            PICalc = t.PICalc_Amt,
            PrlColl = t.PrlColl_Amt,
            IntColl = t.IntColl_Amt,
            PIColl = t.PIColl_Amt,
            CanAct = reason == null,
            Reason = reason
        };

        // =====================================================================
        // Day End
        // =====================================================================

        public async Task<string?> CalculateForDayEndAsync(DateTime processDate, decimal usrId, decimal yrId, string brCode)
        {
            var day = processDate.Date;
            if (!await IsEcsAsync(brCode)) return null;
            bool closing = await _unitOfWork.EcsDemand.IsLastBusinessDayOfMonthAsync(day,brCode);
            if (await AutomaticAsync(brCode,day))
                return await FinaliseAsync(day,usrId,yrId,brCode,closing);
            if (!closing) return null;

            // CalendarHandler owns the branch lock and transaction. Keep the existing
            // demand calculation and recovery format while daily interest is disabled.
            var open = await _unitOfWork.MemberDepositPayment.GetBusinessDayAsync(brCode);
            if (open?.Calendar_Date.Date != day || open.Yr_Id != yrId)
                throw new InvalidOperationException("Check the open business day and financial year.");

            var repo = _unitOfWork.EcsDemand;
            var masters = await repo.GetLiveMastersAsync(brCode, int.MaxValue);
            var start = new DateTime(day.Year, day.Month, 1).AddMonths(1);
            var targets = masters.Where(m => m.DemandDate >= start).ToList();
            if (targets.Count > 1 || targets.Any(m => m.DemandDate >= start.AddMonths(1)))
                throw new InvalidOperationException($"Review conflicting demands for {start:MMM yyyy} or later.");
            var target = targets.SingleOrDefault();
            if (target?.IsDemandUpdated == true)
                return $"Demand {target.Demand_Id} already posted for {target.DemandDate:dd-MM-yyyy}.";

            var previous = masters.Except(targets).ToList();
            var due = target?.DemandDate?.Date ?? NextDueDate(previous.FirstOrDefault(), day);
            if (due < start || due >= start.AddMonths(1))
                throw new InvalidOperationException($"Check the outstanding demand period due {due:dd-MM-yyyy}.");
            var blockers = await CalculateBlockersAsync(due, brCode, previous);
            if (blockers.Count > 0) throw new InvalidOperationException(blockers[0]);

            if (previous.FirstOrDefault() is { } prior &&
                (await repo.GetStatusRowsForUpdateAsync(prior.Demand_Id, brCode)).Any(o => !o.Is_Recovery_Saved))
                throw new InvalidOperationException($"Complete the pending office recoveries for {prior.DemandDate:dd-MM-yyyy}.");

            var dueYear = await _unitOfWork.FinalDemand.YearAsync(brCode, due);
            List<Mem_Demand> carried = [];
            if (target != null)
            {
                var old = await repo.GetMasterForUpdateAsync(target.Demand_Id, brCode);
                var lines = await repo.GetLinesAsync(target.Demand_Id, brCode, true);
                var offices = await repo.GetStatusRowsForUpdateAsync(target.Demand_Id, brCode);
                if (old == null || old.IsDemandUpdated || old.IsRecoveryAppropriated || old.IsRecoveryUpdated ||
                    old.Ecs41_Origin != null || offices.Any(o => o.Is_Appropriated || o.Is_Recovery_Saved))
                    throw new InvalidOperationException($"Review preliminary demand {target.Demand_Id} before closing.");
                carried = Sundry(lines, legacy: true);
                old.DemandMaster_Delete = true;
                foreach (var l in lines) l.Is_Active = false;
                foreach (var o in offices) o.is_Active = false;
                await _unitOfWork.CompleteAsync();
            }

            var build = await CalculateAsync(due, day, usrId, yrId, brCode, carried: carried);
            if (build.Lines.Count == 0) return $"No demand due {due:dd-MM-yyyy}.";
            var master = await PersistAsync(build, due, day, usrId, yrId, brCode, null, null);
            var counts = await PostAccountsAsync(master.Demand_Id, due, usrId, dueYear, brCode, build.Lines, build, false);
            await PostSundryAsync(master, build.Lines, carried, due, dueYear);
            master.IsDemandUpdated = true;
            await _unitOfWork.CompleteAsync();
            return $"Demand {master.Demand_Id} posted for {due:dd-MM-yyyy}: {counts.Loans} loans, " +
                $"{counts.Deposits} deposits, {counts.Rds} RDs, {carried.Count} sundry.";
        }

        // =====================================================================
        // Calculation
        // =====================================================================

        private async Task<(int Loans,int Deposits,int Rds)> PostAccountsAsync(decimal demandId,DateTime due,
            decimal user,decimal year,string branch,List<Mem_Demand> saved,Build fresh,bool final)
        {
            double RdCurrent(Mem_Demand line) => final ? fresh.RdCurrent[line.TD_Id] : line.RD_Demand;
            var alloc = await _unitOfWork.EcsDemand.CreateIdAllocatorAsync(branch);
            var zero = alloc.ZeroId;
            await alloc.PrimeSerialsAsync(
                saved.Where(l => l.Demand_Type == "L").Select(l => l.Loan_Id),
                saved.Where(l => l.Demand_Type == "D").Select(l => l.Mem_Id),
                saved.Where(l => l.Demand_Type == "R").Select(l => l.TD_Id));

            var loanTrns = new List<Loan_Trn>();
            foreach (var l in saved.Where(l => l.Demand_Type == "L"
                         && l.Loan_Prl_Current + l.Loan_Int_Current + l.Loan_PI_Current > 0))
            {
                bool penalApplies = fresh.Loans.TryGetValue(l.Loan_Id, out var loan)
                                    && EcsInterestCalculator.PenalApplies(loan.PIApplication);
                loanTrns.Add(new Loan_Trn
                {
                    Trn_Id = alloc.NextLoanTrnId(),
                    Loan_Id = l.Loan_Id,
                    Demand_Id = demandId,
                    Trn_Status = "D",
                    Trn_Date = due,
                    Due_Date = due,
                    Prl_Sched = l.Loan_Prl_Current,
                    Prl_Dem = l.Loan_Prl_Current,
                    IntCalc_Amt = final ? 0 : l.Loan_Int_Current,
                    IntCalc_Date = due,                       // always, even when 0 (spec 12 §5)
                    PICalc_Amt = !final && penalApplies ? l.Loan_PI_Current : 0,
                    PICalc_Date = penalApplies ? due : null,
                    Trn_SlNo = alloc.NextLoanTrnSlNo(l.Loan_Id),
                    TrnTr_Oe = false,
                    TrnTr_Delete = false,
                    Voc_Id = zero,
                    Usr_Id = user,
                    Yr_Id = year,
                    BrCode = branch,
                    Voc_Status = "V"
                });
            }

            var depositTrns = saved.Where(l => l.Demand_Type == "D" && l.Deposit_Current + l.Deposit_PI_Current > 0)
                .Select(l => new Deposit_Trn
                {
                    Trn_Id = alloc.NextDepositTrnId(),
                    Deposit_Id = l.Deposit_Id,
                    Mem_Id = l.Mem_Id,
                    Demand_Id = demandId,
                    Status = "D",
                    Trn_Date = due,
                    Due_Date = due,
                    Demand_Amount = l.Deposit_Current,
                    Penal_Interest_Calculated_Amount = l.Deposit_PI_Current,
                    Penal_Interest_Calculated_Date = l.Deposit_PI_Current > 0 ? due : null,
                    Is_Opening_Entry = false,
                    Is_Active = true,
                    Trn_SlNo = alloc.NextDepositTrnSlNo(l.Mem_Id, l.Deposit_Id),
                    Voc_Id = zero,
                    Usr_Id = user,
                    Yr_Id = year,
                    BrCode = branch
                }).ToList();

            var rdTrns = saved.Where(l => l.Demand_Type == "R" && RdCurrent(l) + l.RD_PI_Calc > 0)
                .Select(l => new TermDeposit_Trn
                {
                    TDTrn_Id = alloc.NextRdTrnId(),
                    Trn_Date = due,
                    TD_Id = l.TD_Id,
                    DepositDemandAmount = RdCurrent(l),
                    PenalCalculatedAmount = l.RD_PI_Calc,
                    PenalAppliedDate = l.RD_PI_Calc > 0 ? due : null,
                    NoOfInstalments = l.RD_NoOf_Instalments,
                    InstalmentAmount = (int)Math.Round(l.RD_Instalment, MidpointRounding.AwayFromZero),
                    Demand_Id = demandId,
                    TDCalc_Id = 0,
                    TD_OE = false,
                    TD_Delete = false,
                    Trn_SlNo = alloc.NextRdTrnSlNo(l.TD_Id),
                    Voc_Id = zero,
                    Usr_Id = user,
                    Yr_Id = year,
                    BrCode = branch,
                    Voc_Status = "V"
                }).ToList();

            await _unitOfWork.EcsDemand.AddPostingAsync(loanTrns, depositTrns, rdTrns);
            await _unitOfWork.CompleteAsync();
            await _unitOfWork.FinalDemand.VerifyPostingAsync(branch,demandId,year,due,loanTrns,depositTrns,rdTrns);
            return (loanTrns.Count,depositTrns.Count,rdTrns.Count);
        }

        private sealed class Build
        {
            public Dictionary<decimal,double> RdCurrent { get; } = new();
            public Dictionary<decimal,decimal> SalaryEstimates { get; } = new();
            public List<Ecs41Projection> Projections { get; } = [];
            public List<EcsInterestAllocation> Allocations { get; } = [];
            public List<Mem_Demand> Lines { get; } = new();
            public Dictionary<decimal, EcsDemandMemberRow> Members { get; set; } = new();
            public HashSet<decimal> StopEntries { get; set; } = new();
            public Dictionary<decimal, EcsDemandLoanRow> Loans { get; } = new();
            public Dictionary<string, string> Labels { get; } = new();
            public List<string> Warnings { get; } = new();
        }

        private async Task<Build> CalculateAsync(DateTime due, DateTime calcDate, decimal usrId, decimal yrId, string brCode,
            EcsDemandMemberRow? member = null, List<Mem_Demand>? carried = null, DateOnly? shadowOpening = null, EcsProductRules? shadowRules = null)
        {
            var repo = _unitOfWork.EcsDemand;
            var build = new Build();
            decimal zero = decimal.TryParse(brCode + "0000000", out var z) ? z : 0;
            var calculated = DateOnly.FromDateTime(calcDate.Date);
            var cutover=shadowOpening ?? await _unitOfWork.DepositInterest.CutoverAsync(brCode,calculated);
            var through=cutover==null ? due : calcDate.Date.AddDays(1);
            var penalties=cutover==null ? null : await _unitOfWork.FinalDemand.PenaltiesAsync(brCode,due);
            var daily=cutover==null ? null : await _unitOfWork.DailyLoanInterest.ReadAsync(brCode,calculated,
                DateOnly.FromDateTime(due).AddDays(-1),rehearsal:shadowRules);
            var accounts=daily?.Accounts.ToDictionary(a=>a.Loan.Loan_Id);

            if (member == null)
                build.Members = (await repo.GetMembersAsync(brCode)).ToDictionary(m => m.MemId);
            else
                build.Members.Add(member.MemId, member);
            build.StopEntries = (await repo.GetStoppedMemberIdsAsync(due, brCode, member?.MemId)).ToHashSet();
            bool Stopped(EcsDemandMemberRow m) => EcsDemandCalculator.IsStopped(m.MemberStatus, build.StopEntries.Contains(m.MemId));
            bool Active(EcsDemandMemberRow m) => m.MemberStatus == 1;

            Mem_Demand NewLine(string type, EcsDemandMemberRow m) => new()
            {
                Demand_Type = type,
                Mem_Id = m.MemId,
                Calculated_Date = calculated,
                Debtor_Led_Id = zero,
                TD_Id = zero,
                DueBy_Led_Id = zero,
                Creditor_Led_Id = zero,
                RD_PI_Application_Date2 = NoDate,
                Voc_Id = zero,
                Usr_Id = usrId,
                Yr_Id = yrId,
                BrCode = brCode,
                Is_Active = true,
                Stop_Demand = Stopped(m)
            };

            // ----- loans (§4.1, §4.2) -----
            var loans = await repo.GetOpenLoansAsync(brCode, member?.MemId);
            var loanIds = member == null ? null : loans.Select(l => l.LoanId).ToList();
            var sums = (await repo.GetLoanSumsAsync(brCode, through, loanIds)).ToDictionary(s => s.LoanId);
            // An open loan can have unpaid booked interest or penal after its principal is repaid.
            // Keep those ledger balances in demand until they are collected or the loan is closed.
            var candidates = loans.Where(l => build.Members.ContainsKey(l.MemId) && sums.TryGetValue(l.LoanId, out var s)
                                              && (s.Disb - s.PrlColl > Tolerance || s.IntCalc - s.IntColl > Tolerance
                                                  || s.PICalc - s.PIColl > Tolerance)).ToList();
            int orphanLoans = loans.Count(l => !build.Members.ContainsKey(l.MemId) && sums.TryGetValue(l.LoanId, out var s)
                                               && (s.Disb - s.PrlColl > Tolerance || s.IntCalc - s.IntColl > Tolerance
                                                   || s.PICalc - s.PIColl > Tolerance));
            if (orphanLoans > 0)
                build.Warnings.Add($"{orphanLoans} open loan(s) with a balance belong to closed or deleted members and are not demanded.");

            var ids = candidates.Select(l => l.LoanId).ToList();
            var trns = daily?.Rows ?? (await repo.GetLoanTrnRowsAsync(ids, brCode, through)).ToLookup(t => t.Loan_Id);
            var rois = daily?.Rates ?? (await repo.GetRoiRowsAsync(ids, brCode, due)).ToLookup(r => r.Loan_Id);

            foreach (var l in candidates)
            {
                var m = build.Members[l.MemId];
                build.Loans[l.LoanId] = l;
                build.Labels[$"L:{l.LoanId}"] = $"{l.SchemeName} {l.LoanNo}".Trim();
                if (l.FirstPrlDueDate == null)
                    build.Warnings.Add($"Loan {l.LoanNo} has no first principal due date; only interest is demanded.");

                var input = new EcsDemandLoan(l.LoanId, l.InstType, l.DemFrequency, l.IntApplication, l.PIApplication,
                    l.AdvPrlApplication, l.InstAmt, l.PrlPrd, l.FirstPrlDueDate, l.Roi, l.Pi,
                    trns[l.LoanId].Select(t => new EcsDemandLoanTrn(t.Trn_Date, t.Trn_Status, t.Disb_Date, t.Disb_Amt, t.Prl_Dem,
                        t.PrlColl_Amt, t.IntCalc_Amt, t.IntColl_Amt, t.IntCalc_Date, t.PICalc_Amt, t.PIColl_Amt, t.PICalc_Date)).ToList(),
                    rois[l.LoanId].Select(r => new EcsRateEvent(r.Roi_Wef, r.Roi, r.Pi)).ToList());
                var f = daily==null ? EcsDemandCalculator.Loan(input,due,EcsDemandCalculator.InterestStopDate(m.IsExpired,m.ExpiredDate))
                    : DailyFigures(input,accounts![l.LoanId],daily,calculated,DateOnly.FromDateTime(due),
                        cutover!.Value,usrId,yrId,build,carried!=null && shadowOpening==null);
                if (f.Total <= 0) continue;

                var line = NewLine("L", m);
                line.Loan_Id = l.LoanId;
                line.Prl_Schedule = f.PrlCurrent;
                line.Loan_Oustanding = f.Outstanding;
                line.Loan_Prl_Arrear = f.PrlArrear;
                line.Loan_Int_Arrear = f.IntArrear;
                line.Loan_PI_Arrear = f.PiArrear;
                line.Loan_Prl_Current = f.PrlCurrent;
                line.Loan_Int_Current = f.IntCurrent;
                line.Loan_PI_Current = f.PiCurrent;
                line.Loan_Total = f.Total;
                line.Total_Demand = f.Total;
                build.Lines.Add(line);
            }

            var active = build.Members.Values.Where(Active).ToList();

            // ----- deposits (§4.3) -----
            var masters = await repo.GetDepositMastersAsync(brCode);
            if (cutover!=null && (masters.Count==0 || orphanLoans>0))
                throw new InvalidOperationException("Check member deposit configuration and open loan holders.");
            if (masters.Count > 0 && active.Count > 0)
            {
                var options = (await repo.GetDepositOptionsAsync(brCode, due, member?.MemId))
                    .GroupBy(o => (o.Mem_Id, o.Deposit_Id))
                    .ToDictionary(g => g.Key, g => g.Last().Option_Amount);   // ordered by Wef, Option_Id
                var dueOnly = DateOnly.FromDateTime(due);
                var rates = await repo.GetDepositRoiAsync(brCode);
                var depSums = (await repo.GetDepositSumsAsync(brCode, through, member?.MemId)).ToDictionary(s => (s.MemId, s.DepositId));

                foreach (var dm in masters)
                {
                    build.Labels[$"D:{dm.Deposit_Id}"] = dm.Deposit_Name ?? $"Deposit {dm.Deposit_Id}";
                    bool hasPenalLedger = dm.PI_Led_Id is > 0;
                    double penalRate = hasPenalLedger
                        ? rates.Where(r => r.Deposit_Id == dm.Deposit_Id && r.Wef.HasValue && r.Wef.Value <= dueOnly)
                               .OrderBy(r => r.Wef).LastOrDefault()?.Penal_Interest_Rate ?? 0
                        : 0;
                    foreach (var m in active)
                    {
                        depSums.TryGetValue((m.MemId, dm.Deposit_Id), out var s);
                        double? option = options.TryGetValue((m.MemId, dm.Deposit_Id), out var o) ? o : null;
                        var input = new EcsDemandDeposit(dm.Deposit_Id, dm.Percentage, dm.Fixed_Amount, dm.Maximum_Amount,
                            dm.Frequency, dm.Demand_Month, dm.Is_Arrear_Demand_Applicable, option, penalRate,
                            s?.Demand ?? 0, s?.Receipt ?? 0,
                            hasPenalLedger ? s?.PiCalc ?? 0 : 0, hasPenalLedger ? s?.PiReceived ?? 0 : 0);
                        var f = EcsDemandCalculator.Deposit(input, m.BasicPay, due);
                        if (penalties!=null)
                            f=f with { PiCurrent=Unrecorded(f.PiCurrent,penalties.Deposit.GetValueOrDefault((m.MemId,dm.Deposit_Id))) };
                        if (f.Total <= 0) continue;

                        var line = NewLine("D", m);
                        line.Deposit_Id = dm.Deposit_Id;
                        line.Deposit_Arrear = f.Arrear;
                        line.Deposit_Current = f.Current;
                        line.Deposit_PI_Arrear = f.PiArrear;
                        line.Deposit_PI_Current = f.PiCurrent;
                        line.Deposit_Total = f.Total;
                        line.Total_Demand = f.Total;
                        build.Lines.Add(line);
                    }
                }
            }

            // ----- recurring deposits (§4.4) -----
            var activeIds = active.Select(m => m.MemId).ToHashSet();
            foreach (var rd in (await repo.GetOpenRdsAsync(brCode, due, member?.MemId,cutover==null ? null : calcDate.Date)).Where(r => activeIds.Contains(r.MemId)))
            {
                var m = build.Members[rd.MemId];
                build.Labels[$"R:{rd.TdId}"] = $"RD {rd.TdNo}";
                var f = EcsDemandCalculator.Rd(new EcsDemandRd(rd.TdId, rd.ValueDate, rd.PeriodInMonths, rd.Instalment,
                    rd.Received, rd.PenalCalc, rd.PenalReceived, rd.PenalRate), due);
                if (f.Total <= 0) continue;

                if (penalties!=null)
                {
                    f=f with { PiCurrent=Unrecorded(f.PiCurrent,penalties.Rd.GetValueOrDefault(rd.TdId)) };
                    var previous=Math.Max(0,penalties.RdDemand.GetValueOrDefault(rd.TdId)-(decimal)rd.Received);
                    build.RdCurrent[rd.TdId]=Unrecorded(f.Demand,previous);
                    if (f.Total<=0) continue;
                }
                var line = NewLine("R", m);
                line.TD_Id = rd.TdId;
                line.RD_Instalment = f.Instalment;
                line.RD_NoOf_Instalments = f.MissedInstalments;
                line.RD_Demand = f.Demand;
                line.RD_PI_Arrear = f.PiArrear;
                line.RD_PI_Calc = f.PiCurrent;
                line.RD_PI_Application_Date = f.PiCurrent > 0 ? due : null;
                line.RD_Total = f.Total;
                line.Total_Demand = f.Total;
                build.Lines.Add(line);
            }

            // A non-null list, even empty, is the only sundry source at close.
            if (carried!=null)
            {
                foreach (var old in carried)
                {
                    if (!build.Members.TryGetValue(old.Mem_Id,out var holder))
                        throw new InvalidOperationException($"Missing preliminary debtor {old.Mem_Id}.");
                    var line=NewLine("S",holder);
                    line.Debtor_Led_Id=old.Debtor_Led_Id;
                    line.Debtor_Arrear=old.Debtor_Arrear;
                    line.Debtor_Current=old.Debtor_Current;
                    line.Total_Demand=line.Debtor_Total=old.Debtor_Total;
                    build.Lines.Add(line);
                }
                return build;
            }
            // ----- due-to (§4.5) -----
            foreach (var d in (await repo.GetDueToSumsAsync(brCode, due, member?.MemId)).Where(d => activeIds.Contains(d.MemId)))
            {
                double amount = EcsDemandCalculator.DueTo(d.Payments, d.Receipts);
                if (amount <= 0) continue;
                build.Labels[$"S:{d.LedId}"] = d.LedName ?? $"Ledger {d.LedId}";

                var line = NewLine("S", build.Members[d.MemId]);
                line.Debtor_Led_Id = d.LedId;
                line.Debtor_Current = amount;
                line.Debtor_Total = amount;
                line.Total_Demand = amount;
                build.Lines.Add(line);
            }

            return build;
        }

        // =====================================================================
        // Guards
        // =====================================================================

        private async Task<string?> CommonGuardsAsync(EcsUserContextVM ctx)
        {
            if (!await IsEcsAsync(ctx.BrCode)) return "ECS Demand Calculation is available only to ECS societies.";
            return await CheckBusinessDayAsync(ctx);
        }

        private async Task<string?> CheckBusinessDayAsync(EcsUserContextVM ctx)
        {
            var open = await _unitOfWork.EcsDemand.GetOpenBusinessDayAsync(ctx.BrCode);
            if (open == null) return "No business day is open. Begin the day first.";
            if (open.Value.Date != ctx.CurrentDate.Date)
                return $"The business day has changed since you logged in (open business day: {open.Value:dd-MM-yyyy}). Log in again.";
            return null;
        }

        private async Task<bool> IsEcsAsync(string brCode)
        {
            if (string.IsNullOrEmpty(brCode)) return false;
            var society = await _unitOfWork.General.GetSocietyData(brCode);
            return (society?.Bank_Type ?? 0).ToInstitutionType() == InstitutionType.ECS;
        }

        /// <summary>§7: previous demand posted, one live demand per due date, due dates move forward.</summary>
        private static Task<List<string>> CalculateBlockersAsync(DateTime due, string brCode, List<Mem_Demand_Master> liveMasters)
        {
            var reasons = new List<string>();
            var latest = liveMasters.OrderByDescending(m => m.DemandDate).ThenByDescending(m => m.Demand_Id).FirstOrDefault();
            if (liveMasters.Any(m => m.DemandDate?.Date == due))
                reasons.Add($"A demand for {due:dd-MM-yyyy} already exists.");
            else if (latest?.DemandDate != null && due < latest.DemandDate.Value.Date)
                reasons.Add($"The due date must be after the last demand's due date ({latest.DemandDate:dd-MM-yyyy}).");
            if (latest != null && !latest.IsDemandUpdated && latest.DemandDate?.Date != due)
                reasons.Add($"The demand for {latest.DemandDate:dd-MM-yyyy} is calculated but not posted. Review the preliminary calculation before month-end.");
            // Spec 13 §8: the next demand's arrears assume every office's recovery of this one is saved.
            else if (latest != null && latest.IsDemandUpdated && !latest.IsRecoveryUpdated && latest.DemandDate?.Date != due)
                reasons.Add($"The salary recovery against the demand for {latest.DemandDate:dd-MM-yyyy} is not saved for every office. Save it on the Recovery Appropriation page first.");
            return Task.FromResult(reasons);
        }

        // =====================================================================
        // Mapping
        // =====================================================================

        private static bool NextMonth(DateTime due, DateTime day) =>
            new DateTime(day.Year, day.Month, 1).AddMonths(1) == new DateTime(due.Year, due.Month, 1);

        private static DateTime NextDueDate(Mem_Demand_Master? latest, DateTime businessDay)
        {
            if (latest?.DemandDate != null)
                return (latest.NextDemandDate ?? EcsDemandCalculator.NextDemandDate(latest.DemandDate.Value)).Date;
            var d = businessDay.Date;
            return new DateTime(d.Year, d.Month, 1).AddMonths(1);
        }

        private static decimal AccountId(Mem_Demand l) => l.Demand_Type switch
        {
            "L" => l.Loan_Id,
            "D" => l.Deposit_Id,
            "R" => l.TD_Id,
            "S" => l.Debtor_Led_Id,
            _ => 0
        };

        private static EcsDemandMasterVM ToMasterVM(Mem_Demand_Master m, List<EcsDemandTotalRow> totals)
        {
            var mine = totals.Where(t => t.DemandId == m.Demand_Id).ToList();
            return new EcsDemandMasterVM
            {
                DemandId = m.Demand_Id,
                Origin = m.Ecs41_Origin, Version = m.Ecs41_Version,
                DueDate = m.DemandDate?.Date ?? DateTime.MinValue,
                CalculationDate = m.DemandCalculationDate,
                NextDemandDate = m.NextDemandDate,
                IsPosted = m.IsDemandUpdated,
                IsRecoveryAppropriated = m.IsRecoveryAppropriated,
                IsRecoveryUpdated = m.IsRecoveryUpdated,
                Lines = mine.Sum(t => t.Lines),
                Total = EcsDemandCalculator.R2(mine.Sum(t => t.Total))
            };
        }

        private static EcsDemandLineVM ToLineVM(Mem_Demand l, Dictionary<string, string> labels)
        {
            var vm = new EcsDemandLineVM { Type = l.Demand_Type ?? "", AccountId = AccountId(l), Total = l.Total_Demand };
            vm.Account = labels.TryGetValue($"{vm.Type}:{vm.AccountId}", out var lbl) ? lbl : null;
            vm.LedgerName = vm.Account;
            switch (l.Demand_Type)
            {
                case "L":
                    vm.PrincipalArrear = l.Loan_Prl_Arrear; vm.PrincipalCurrent = l.Loan_Prl_Current;
                    vm.InterestArrear = l.Loan_Int_Arrear; vm.InterestCurrent = l.Loan_Int_Current;
                    vm.PenalArrear = l.Loan_PI_Arrear; vm.PenalCurrent = l.Loan_PI_Current;
                    vm.LoanOutstanding = l.Loan_Oustanding;
                    vm.PrincipalOverdue = l.Loan_Prl_Arrear;
                    break;
                case "D":
                    vm.PrincipalArrear = l.Deposit_Arrear; vm.PrincipalCurrent = l.Deposit_Current;
                    vm.PenalArrear = l.Deposit_PI_Arrear; vm.PenalCurrent = l.Deposit_PI_Current;
                    break;
                case "R":
                    vm.PrincipalCurrent = l.RD_Demand;
                    vm.PenalArrear = l.RD_PI_Arrear; vm.PenalCurrent = l.RD_PI_Calc;
                    break;
                case "S":
                    vm.PrincipalArrear = l.Debtor_Arrear; vm.PrincipalCurrent = l.Debtor_Current;
                    break;
            }
            return vm;
        }

        private static readonly (string Type, string Name)[] Components =
        {
            ("L", "Loans"), ("D", "Deposits"), ("R", "Recurring deposits"), ("S", "Due-to")
        };

        private static EcsDemandSummaryVM Summarise(List<Mem_Demand> lines, Dictionary<decimal, EcsDemandMemberRow> members,
            Dictionary<string, string> labels, Dictionary<decimal, string> officeNames, bool withMembers)
        {
            var vms = lines.Select(l => (Line: l, Vm: ToLineVM(l, labels))).ToList();
            var summary = new EcsDemandSummaryVM
            {
                LineCount = lines.Count,
                MemberCount = lines.Select(l => l.Mem_Id).Distinct().Count(),
                StoppedMemberCount = lines.Where(l => l.Stop_Demand).Select(l => l.Mem_Id).Distinct().Count(),
                GrandTotal = EcsDemandCalculator.R2(lines.Sum(l => l.Total_Demand))
            };

            foreach (var (type, name) in Components)
            {
                var of = vms.Where(x => x.Vm.Type == type).ToList();
                if (of.Count == 0) continue;
                summary.Components.Add(new EcsDemandComponentTotalVM
                {
                    Type = type,
                    Name = name,
                    Lines = of.Count,
                    StoppedLines = of.Count(x => x.Line.Stop_Demand),
                    PrincipalArrear = EcsDemandCalculator.R2(of.Sum(x => x.Vm.PrincipalArrear)),
                    PrincipalCurrent = EcsDemandCalculator.R2(of.Sum(x => x.Vm.PrincipalCurrent)),
                    InterestArrear = EcsDemandCalculator.R2(of.Sum(x => x.Vm.InterestArrear)),
                    InterestCurrent = EcsDemandCalculator.R2(of.Sum(x => x.Vm.InterestCurrent)),
                    PenalArrear = EcsDemandCalculator.R2(of.Sum(x => x.Vm.PenalArrear)),
                    PenalCurrent = EcsDemandCalculator.R2(of.Sum(x => x.Vm.PenalCurrent)),
                    Total = EcsDemandCalculator.R2(of.Sum(x => x.Vm.Total))
                });
            }

            decimal OfficeOf(decimal memId) => members.TryGetValue(memId, out var m) ? m.OfficeId : 0;
            string OfficeName(decimal officeId) =>
                officeNames.TryGetValue(officeId, out var n) ? n : officeId == 0 ? "—" : $"Office {officeId}";
            summary.Offices = lines.GroupBy(l => OfficeOf(l.Mem_Id)).Select(g => new EcsDemandOfficeTotalVM
            {
                OfficeId = g.Key,
                OfficeName = OfficeName(g.Key),
                Members = g.Select(l => l.Mem_Id).Distinct().Count(),
                StoppedMembers = g.Where(l => l.Stop_Demand).Select(l => l.Mem_Id).Distinct().Count(),
                Loans = EcsDemandCalculator.R2(g.Where(l => l.Demand_Type == "L").Sum(l => l.Total_Demand)),
                Deposits = EcsDemandCalculator.R2(g.Where(l => l.Demand_Type == "D").Sum(l => l.Total_Demand)),
                Others = EcsDemandCalculator.R2(g.Where(l => l.Demand_Type is "R" or "S").Sum(l => l.Total_Demand)),
                Total = EcsDemandCalculator.R2(g.Sum(l => l.Total_Demand))
            }).OrderBy(o => o.OfficeName, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.OfficeId).ToList();

            if (withMembers)
            {
                summary.Members = vms.GroupBy(x => x.Line.Mem_Id).Select(g =>
                {
                    members.TryGetValue(g.Key, out var m);
                    return new EcsDemandMemberVM
                    {
                        MemId = g.Key,
                        MemberNo = m?.MemberNo ?? g.Key.ToString(),
                        MemberName = m?.MemberName,
                        PerNo = m?.PerNo,
                        OfficeId = m?.OfficeId ?? 0,
                        OfficeName = OfficeName(m?.OfficeId ?? 0),
                        Stopped = g.Any(x => x.Line.Stop_Demand)
                            || (m?.MemberStatus == 2 && !g.Any(x => x.Line.Is_Recovery_Saved)),
                        Total = EcsDemandCalculator.R2(g.Sum(x => x.Vm.Total)),
                        Lines = g.Select(x => x.Vm).OrderBy(v => Array.FindIndex(Components, c => c.Type == v.Type)).ToList()
                    };
                }).OrderBy(m => m.MemberNo, StringComparer.OrdinalIgnoreCase).ToList();
            }
            return summary;
        }

        // =====================================================================
        // Results
        // =====================================================================

        private static EcsDemandResultVM Fail(string message, List<string>? reasons = null) =>
            new() { Success = false, Message = message, Reasons = reasons ?? new() };

        private static InvalidOperationException Wrap(Exception ex, string nothingDone)
        {
            var baseMsg = ex.GetBaseException().Message;
            if (baseMsg.Contains("duplicate key", StringComparison.OrdinalIgnoreCase) || baseMsg.Contains("23505"))
                return new InvalidOperationException($"Another user saved at the same time. {nothingDone} Please try again.");
            return new InvalidOperationException($"{ex.Message} {nothingDone}");
        }
    }
}
