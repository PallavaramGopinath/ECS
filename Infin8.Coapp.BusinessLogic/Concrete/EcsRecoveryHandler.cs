using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Utility.Enums;

namespace Infin8.Coapp.BusinessLogic
{
    /// <summary>
    /// ECS Recovery Appropriation (spec 13): per pay office of a posted demand, split the employer's remittance across
    /// the demand (<see cref="EcsDemandAppropriator"/>), save it as receipts with one voucher, or undo either step.
    /// </summary>
    public partial class EcsRecoveryHandler : IEcsRecoveryHandler
    {
        private const double Tolerance = 0.005;
        private const int VocTypeAdjustment = 2;
        private const int VocTrnTypeAdjustment = 2;
        private static readonly DateTime NoDate = new(1900, 1, 1);

        readonly IUnitOfWork _unitOfWork;

        public EcsRecoveryHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        // =====================================================================
        // State
        // =====================================================================

        public async Task<EcsRecoveryStateVM> GetStateAsync(EcsUserContextVM ctx)
        {
            var state = new EcsRecoveryStateVM { BusinessDay = ctx.CurrentDate.Date };
            state.Message = await CheckBusinessDayAsync(ctx);
            state.IsOpenBusinessDay = state.Message == null;

            var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(ctx.BrCode, 24);
            var posted = masters.Where(m => m.IsDemandUpdated && m.DemandDate != null).ToList();
            // Demands still being recovered, plus the latest fully saved one (so its saves can be deleted).
            var shown = posted.Where(m => !m.IsRecoveryUpdated).ToList();
            var lastSaved = posted.FirstOrDefault(m => m.IsRecoveryUpdated);
            if (lastSaved != null) shown.Add(lastSaved);

            var names = await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(ctx.BrCode);
            foreach (var m in shown.OrderByDescending(m => m.DemandDate))
            {
                var statuses = await _unitOfWork.EcsDemand.GetStatusRowsForUpdateAsync(m.Demand_Id, ctx.BrCode);
                var stats = (await _unitOfWork.EcsRecovery.GetMemberStatsAsync(m.Demand_Id, ctx.BrCode)).ToLookup(s => s.OfficeId);
                var byOffice = statuses.ToLookup(s => s.Office_Id);
                var vocNos = await _unitOfWork.EcsRecovery.GetVoucherNosAsync(statuses.Select(s => s.Voc_Id), ctx.BrCode);
                var users = await UserNamesAsync(statuses, ctx.BrCode);
                var officeIds = byOffice.Select(g => g.Key).Union(stats.Select(g => g.Key)).Order();
                state.Demands.Add(new EcsRecoveryDemandVM
                {
                    DemandId = m.Demand_Id,
                    DueDate = m.DemandDate!.Value.Date,
                    IsRecoveryAppropriated = m.IsRecoveryAppropriated,
                    IsRecoveryUpdated = m.IsRecoveryUpdated,
                    HasLaterDemand = masters.Any(x => x.DemandDate > m.DemandDate),
                    Offices = officeIds.Select(id => BuildOffice(m.Demand_Id, id, ctx.BrCode, byOffice[id].ToList(),
                        stats[id], names, vocNos, users)).ToList()
                });
            }
            return state;
        }

        public async Task<EcsRecoveryOfficeDetailVM?> GetOfficeAsync(decimal demandId, decimal officeId, EcsUserContextVM ctx)
        {
            var brCode = ctx.BrCode;
            var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(brCode, 1000);
            var master = masters.FirstOrDefault(m => m.Demand_Id == demandId);
            if (master?.DemandDate == null || !master.IsDemandUpdated || master.Voc_Status!="V" ||
                master.Ecs41_Origin=="preliminary") return null;
            var projections=master.Ecs41_Origin=="final"
                ? (await Interest.ProjectionsAsync(brCode,demandId)).ToLookup(p=>p.Request.Detail_Id) : null;
            var statuses = (await _unitOfWork.EcsDemand.GetStatusRowsForUpdateAsync(demandId, brCode)).Where(s => s.Office_Id == officeId).ToList();
            var stats = await _unitOfWork.EcsRecovery.GetMemberStatsAsync(demandId, brCode, officeId);
            if (statuses.Count == 0 && stats.Count == 0) return null;
            var office = await BuildOfficeAsync(demandId, officeId, brCode, statuses, stats);
            if (office.Conflict != null) throw new EcsRecoveryException(office.Conflict);
            var status = statuses.Single();
            var amounts = stats.ToDictionary(s => s.MemId);
            var lines = await _unitOfWork.EcsRecovery.GetOfficeLinesAsync(demandId, officeId, brCode, forUpdate: false);
            var members = await _unitOfWork.EcsRecovery.GetOfficeMembersAsync(officeId, brCode);

            var labels = await _unitOfWork.EcsDemand.GetAccountLabelsAsync(lines.Where(l => l.Demand_Type != "A"), brCode);
            foreach (var kv in await _unitOfWork.EcsRecovery.GetLoanLabelsAsync(lines.Where(l => l.Demand_Type == "A").Select(l => l.Loan_Id), brCode))
                labels[$"L:{kv.Key}"] = kv.Value;

            var isOwnAppropriation = IsOwn(status, ctx);
            var detail = new EcsRecoveryOfficeDetailVM
            {
                DemandId = demandId,
                DueDate = master.DemandDate.Value.Date,
                RecoveryDate = master.DemandDate.Value.Date,
                ApplicationDate = ctx.CurrentDate.Date,
                IsOwnAppropriation = isOwnAppropriation,
                CanSaveRecovery = HasSaveRole(ctx) && !status.Is_Recovery_Saved && !isOwnAppropriation,
                Office = office,
                OpenOfficeMembers = members.Count(m => !m.IsInactive)
            };

            bool revised = status.Is_Appropriated;
            var byMember = lines.GroupBy(l => l.Mem_Id);
            var memberRows = members.ToDictionary(m => m.MemId);
            foreach (var m in await _unitOfWork.EcsRecovery.GetMembersByIdAsync(lines.Select(l => l.Mem_Id).Except(memberRows.Keys), brCode))
                memberRows[m.MemId] = m;
            foreach (var ml in byMember)
            {
                var memId = ml.Key;
                memberRows.TryGetValue(memId, out var mr);
                if (!status.Is_Appropriated && mr?.IsInactive == true) continue;
                var vm = new EcsRecoveryMemberVM
                {
                    MemId = memId,
                    MemberNo = mr?.MemberNo ?? memId.ToString(),
                    PerNo = mr?.PerNo,
                    MemberName = mr?.MemberName ?? "(closed member)",
                    Stopped = ml.Any(IsDemandLine) && ml.Where(IsDemandLine).All(l => l.Stop_Demand),
                    IsOpen = mr?.IsOpen == true,
                    Demand = amounts.GetValueOrDefault(memId)?.Demand ?? 0,
                    RevisedDemand = amounts.GetValueOrDefault(memId)?.RevisedDemand ?? 0,
                    Recovery = R(ml.Sum(l => l.Total_Collection)),
                    Loan = R(ml.Where(l => l.Demand_Type == "L").Sum(l => l.Loan_Total_Collection)),
                    Deposit = R(ml.Where(l => l.Demand_Type == "D").Sum(l => l.Deposit_Total_Collection)),
                    Other = R(ml.Where(l => l.Demand_Type is "S" or "R").Sum(l => l.Debtor_Total_Collection + l.RD_Total_Receipt)),
                    Advance = R(ml.Where(l => l.Demand_Type == "A").Sum(l => l.Loan_Total_Collection)),
                    Excess = R(ml.Where(l => l.Demand_Type == "B").Sum(l => l.Creditor_Collection)),
                    Lines = ml.Select(l =>
                    {
                        var lineVm=ToLineVM(l,labels,revised);
                        if (projections!=null && projections.Contains(l.Id))
                        {
                            var items=projections[l.Id];
                            var projected=items.Sum(x=>x.Request.Estimate);
                            lineVm.Account+=$" · Projected {projected:N2}";
                            if (revised && items.All(x=>x.Actual.HasValue))
                            {
                                var actual=items.Sum(x=>x.Actual!.Value);
                                lineVm.Account+=$" · Actual {actual:N2} · Difference {actual-projected:N2}";
                            }
                        }
                        return lineVm;
                    }).ToList()
                };
                detail.Members.Add(vm);
            }
            detail.Members = detail.Members.OrderBy(m => m.MemberNo, StringComparer.OrdinalIgnoreCase).ToList();
            detail.Totals = HeadTotals(lines);

            detail.Ledgers = (await _unitOfWork.EcsRecovery.GetLedgersAsync(brCode))
                .Select(l => new EcsRecoveryLedgerVM { LedId = l.LedId, LedName = l.LedName, IsBank = l.IsBank }).ToList();
            detail.DefaultDebitLedId = await _unitOfWork.EcsRecovery.GetLastDebitLedgerAsync(officeId, brCode) ?? 0;

            if (status.Is_Recovery_Saved)
            {
                detail.DeleteSavedBlockedReasons = await DeleteSavedBlockersAsync(master, status, masters, brCode);
                detail.CanDeleteSaved = detail.DeleteSavedBlockedReasons.Count == 0;
            }
            return detail;
        }

        public Task<PostedVoucherPrintVM?> GetPostedVoucherAsync(decimal vocId, string brCode) =>
            _unitOfWork.EcsRecovery.GetPostedVoucherAsync(vocId, brCode);

        // =====================================================================
        // Appropriate (§4)
        // =====================================================================

        public async Task<EcsRecoveryResultVM> AppropriateAsync(EcsAppropriateRequestVM request, EcsUserContextVM ctx)
        {
            var brCode = ctx.BrCode;
            var guard = await CommonGuardsAsync(ctx);
            if (guard != null) return Fail(guard);

            _unitOfWork.BeginTransaction();
            try
            {
                await LockAsync(ctx);
                var (master, status, statuses, error) = await LoadOfficeAsync(request.DemandId, request.OfficeId, brCode);
                if (error != null) { _unitOfWork.RollBack(); return Fail(error); }
                if (status!.Is_Recovery_Saved) { _unitOfWork.RollBack(); return Fail("The recovery of this office is already saved."); }
                if (status.Is_Appropriated) { _unitOfWork.RollBack(); return Fail("The recovery of this office is already appropriated. Delete the appropriation first."); }
                var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(brCode, 1000);
                if (masters.Any(m => m.DemandDate > master!.DemandDate && m.IsDemandUpdated))
                {
                    _unitOfWork.RollBack();
                    return Fail("A later demand is already posted, so this demand can no longer be appropriated.");
                }

                // --- the remittance list ---
                var names = await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(brCode);
                var officeMembers = await _unitOfWork.EcsRecovery.GetOfficeMembersAsync(request.OfficeId, brCode);
                var matchedRows = MatchItems(request.Items, officeMembers, master!.Ecs41_Origin=="final");
                var reasons = matchedRows.Where(r => r.Status == "Error").Select(r => $"Row {r.RowNo}: {r.Message}").ToList();
                var amounts = matchedRows.Where(r => r.Status != "Error").ToDictionary(r => r.MemId, r => r.Amount);
                if (reasons.Count > 0)
                {
                    _unitOfWork.RollBack();
                    return Fail("The recovery list has errors. Nothing was appropriated.", reasons);
                }
                if (amounts.Count == 0)
                {
                    _unitOfWork.RollBack();
                    return Fail("Enter at least one recovery amount. (To record that the office remitted nothing, save it without appropriating amounts.)");
                }

                var priorities = await PrioritiesAsync(brCode);
                if (priorities.Count == 0)
                {
                    _unitOfWork.RollBack();
                    return Fail("No collection priority (mem_collection_priority) is set up for this branch.");
                }

                // --- lines, revised demand (§4.1) ---
                var alloc = await _unitOfWork.EcsRecovery.CreateIdAllocatorAsync(brCode);
                var zero = alloc.ZeroId;
                var all = await _unitOfWork.EcsRecovery.GetOfficeLinesAsync(request.DemandId, request.OfficeId, brCode, forUpdate: true);
                foreach (var stale in all.Where(l => l.Demand_Type is "A" or "B")) stale.Is_Active = false;
                var lines = all.Where(IsDemandLine).ToList();
                await ValidateOfficeAsync(master!,request.OfficeId,lines,amounts.Keys,ctx);
                var inputs = await LoadRevisionInputsAsync(lines, amounts.Keys, request.DemandId, master!.DemandDate!.Value, ctx,master.Ecs41_Origin=="final");
                foreach (var l in lines.Where(l => !l.Stop_Demand)) ReviseLine(l, inputs);

                // --- split (§4.2) ---
                var day = ctx.CurrentDate.Date;
                var recoveryDate = DateOnly.FromDateTime(day);
                int recoveryId = await _unitOfWork.EcsRecovery.GetMaxRecoveryIdAsync(brCode) + 1;
                var byMember = lines.ToLookup(l => l.Mem_Id);
                var newLines = new List<Mem_Demand>();
                var unappropriated = new List<string>();
                var memberNos = officeMembers.ToDictionary(m => m.MemId, m => m.MemberNo);

                foreach (var memId in byMember.Select(g => g.Key).Union(amounts.Keys).Distinct())
                {
                    var ml = byMember[memId].ToList();
                    double amount = amounts.GetValueOrDefault(memId);
                    if (amount <= 0)
                    {
                        foreach (var l in ml) EcsDemandAppropriator.ClearCollections(l);
                        continue;
                    }
                    var inDemand = ml.Where(l => l.Demand_Type == "L" && !l.Stop_Demand).Select(l => l.Loan_Id).ToHashSet();
                    var notInDemand = inputs.OpenLoans.Where(x => x.MemId == memId && !inDemand.Contains(x.LoanId))
                        .Select(ToAppropriationLoan).ToList();
                    var result = EcsDemandAppropriator.Appropriate(amount, ml, inputs.AppropriationLoans, notInDemand,
                        priorities, zero, type => NewLine(type, memId, request.DemandId, recoveryId, recoveryDate, zero, alloc, ctx));
                    if (inputs.Daily)
                    {
                        foreach (var extra in result.NewLines) extra.Ecs41_Version=master.Ecs41_Version;
                        if (R(ml.Concat(result.NewLines).Sum(l=>l.Total_Collection)+result.Unappropriated)!=R(amount))
                            throw new EcsRecoveryException($"Check overlapping collection priorities for member {memId}.");
                    }
                    newLines.AddRange(result.NewLines);
                    if (result.Unappropriated > Tolerance)
                        unappropriated.Add($"Member {memberNos.GetValueOrDefault(memId) ?? memId.ToString()}: {result.Unappropriated:N2} left over");
                }
                if (unappropriated.Count > 0)
                {
                    _unitOfWork.RollBack();
                    return Fail("Some recovery could not be appropriated — the branch has no DBY (excess) collection priority.", unappropriated);
                }

                // --- writes (§4.3) ---
                foreach (var l in lines.Where(l => !l.Stop_Demand))
                {
                    l.Recovery_Id = recoveryId;
                    l.Recovery_Date = recoveryDate;
                    l.Is_Appropriated = true;
                }
                if (inputs.Daily)
                {
                    await CheckMappingsAsync(lines.Concat(newLines),brCode);
                    Interest.Stage(inputs.Results);
                }
                await _unitOfWork.EcsRecovery.AddLinesAsync(newLines);
                status.Is_Appropriated = true;
                status.Appropriated_By = ctx.UsrId;
                status.Appropriated_On = DateTime.Now;
                status.Rejected_By = null;
                status.Rejected_On = null;
                status.Reject_Reason = null;
                master!.IsRecoveryAppropriated = statuses!.All(s => s.Is_Appropriated);

                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();

                double total = R(lines.Sum(l => l.Total_Collection) + newLines.Sum(l => l.Total_Collection));
                return new EcsRecoveryResultVM
                {
                    Success = true,
                    Message = $"Recovery of {names.GetValueOrDefault(request.OfficeId) ?? "the office"} appropriated: {amounts.Count} member(s), {total:N2}"
                              + (newLines.Count(l => l.Demand_Type == "B") is > 0 and var ex ? $", {ex} excess." : ".")
                };
            }
            catch (Exception ex)
            {
                _unitOfWork.RollBack();
                throw Wrap(ex, "Nothing was appropriated.");
            }
        }

        private Mem_Demand NewLine(string type, decimal memId, decimal demandId, int recoveryId, DateOnly recoveryDate,
            decimal zero, EcsRecoveryIdAllocator alloc, EcsUserContextVM ctx) => new()
        {
            Id = alloc.NextLineId(),
            Demand_Id = demandId,
            Demand_Type = type,
            Mem_Id = memId,
            Calculated_Date = recoveryDate,
            Recovery_Date = recoveryDate,
            Recovery_Id = recoveryId,
            Loan_Id = zero,
            Debtor_Led_Id = zero,
            TD_Id = zero,
            DueBy_Led_Id = zero,
            Creditor_Led_Id = zero,
            RD_PI_Application_Date2 = NoDate,
            Voc_Id = zero,
            Usr_Id = ctx.UsrId,
            Yr_Id = ctx.YrId,
            BrCode = ctx.BrCode,
            Is_Active = true,
            Is_Appropriated = true
        };

        /// <summary>
        /// Matches sheet rows or typed amounts against open members of the selected pay office (spec 13a §3).
        /// Employee and member numbers must resolve unambiguously within that office.
        /// </summary>
        private static List<EcsSheetPreviewRowVM> MatchItems(IEnumerable<EcsRecoveryItemVM> items,
            List<EcsRecoveryMemberRow> members, bool exact=false)
        {
            static string Norm(string? x) => (x ?? "").Trim().ToUpperInvariant();
            static string NameKey(string? x) => new string(Norm(x).Where(char.IsLetter).ToArray());

            // A CSV opened and re-saved in Excel loses leading zeros (001747 → 1747): when there is no exact match, the
            // ids are compared again with leading zeros stripped on both sides (still unique or an error).
            static string NoZeros(string x) => x.TrimStart('0') is { Length: > 0 } t ? t : "0";
            // A person can have an inactive membership and an active one under the same employee number.
            // Keep inactive member numbers identifiable so an explicit old number cannot redirect a deduction.
            var employees = members.Where(m => !m.IsInactive && !string.IsNullOrWhiteSpace(m.PerNo)).ToList();
            var byPerNo = employees.ToLookup(m => Norm(m.PerNo));
            var byMemberNo = members.Where(m => !string.IsNullOrWhiteSpace(m.MemberNo)).ToLookup(m => Norm(m.MemberNo));
            var byPerNoLoose = employees.ToLookup(m => NoZeros(Norm(m.PerNo)));
            var byMemberNoLoose = members.Where(m => !string.IsNullOrWhiteSpace(m.MemberNo)).ToLookup(m => NoZeros(Norm(m.MemberNo)));
            static List<EcsRecoveryMemberRow> Find(string key, ILookup<string, EcsRecoveryMemberRow> exact, ILookup<string, EcsRecoveryMemberRow> loose)
            {
                if (key.Length == 0) return new();
                var hit = exact[key].ToList();
                return hit.Count > 0 ? hit : loose[NoZeros(key)].ToList();
            }
            var seen = new Dictionary<decimal, int>();
            var result = new List<EcsSheetPreviewRowVM>();
            int index = 0;

            foreach (var item in items)
            {
                index++;
                var row = new EcsSheetPreviewRowVM
                {
                    RowNo = item.RowNo > 0 ? item.RowNo : index,
                    EmployeeNo = item.EmployeeNo?.Trim(),
                    MemberNo = item.MemberNo?.Trim(),
                    SheetName = item.SheetName?.Trim(),
                    Amount = R(item.Amount)
                };
                result.Add(row);
                string? Error(string message) { row.Status = "Error"; row.Message = message; return null; }

                string emp = Norm(item.EmployeeNo), mem = Norm(item.MemberNo);
                if (emp.Length == 0 && mem.Length == 0) { Error("Neither an employee no nor a member no."); continue; }
                if (!double.IsFinite(item.Amount) || row.Amount <= 0) { Error("The amount must be more than zero."); continue; }

                if (exact && item.Amount!=row.Amount) { Error("Use at most two decimal places."); continue; }
                var byEmp = Find(emp, byPerNo, byPerNoLoose);
                var byMem = Find(mem, byMemberNo, byMemberNoLoose);
                if (byEmp.Count > 1) { Error($"Employee no {item.EmployeeNo} matches {byEmp.Count} members in the selected pay office."); continue; }
                if (byMem.Count > 1) { Error($"Member no {item.MemberNo} matches {byMem.Count} members in the selected pay office."); continue; }
                EcsRecoveryMemberRow? e = byEmp.FirstOrDefault(), m = byMem.FirstOrDefault();
                if (m?.IsInactive == true)
                {
                    Error($"Member {m.MemberNo} is inactive and cannot receive a pay-office recovery.");
                    continue;
                }
                if (e != null && m != null && e.MemId != m.MemId)
                {
                    Error($"Employee no {item.EmployeeNo} is member {e.MemberNo} {e.MemberName}, but member no {item.MemberNo} is {m.MemberName}.");
                    continue;
                }
                var found = e ?? m;
                if (found == null)
                {
                    Error(emp.Length > 0 && mem.Length > 0
                        ? $"Neither employee no {item.EmployeeNo} nor member no {item.MemberNo} matches an open member in the selected pay office."
                        : emp.Length > 0 ? $"Employee no {item.EmployeeNo} has no open member in the selected pay office."
                                         : $"Member no {item.MemberNo} has no open member in the selected pay office.");
                    continue;
                }
                row.MemId = found.MemId;
                row.MatchedMemberNo = found.MemberNo;
                row.MatchedName = found.MemberName;
                if (seen.TryGetValue(found.MemId, out var firstRow))
                {
                    Error($"Member {found.MemberNo} is already listed on row {firstRow}.");
                    continue;
                }
                seen[found.MemId] = row.RowNo;
                if (!string.IsNullOrWhiteSpace(row.SheetName) && NameKey(row.SheetName) != NameKey(found.MemberName))
                {
                    row.Status = "Warning";
                    row.Message = "The name on the sheet differs from the member's name.";
                }
            }
            return result;
        }

        // =====================================================================
        // Specimen sheet (spec 13a §3) — the office's members to send to the pay office
        // =====================================================================

        public async Task<EcsSpecimenFileVM?> GetSpecimenAsync(decimal demandId, decimal officeId, string format, EcsUserContextVM ctx)
        {
            var brCode = ctx.BrCode;
            if (!await IsEcsAsync(brCode)) return null;
            var (master, _, _, error) = await LoadOfficeAsync(demandId, officeId, brCode);
            if (error != null) return null;

            var amounts = (await _unitOfWork.EcsRecovery.GetMemberStatsAsync(demandId, brCode, officeId))
                .ToDictionary(s => s.MemId, s => s.Demand);
            var members = await _unitOfWork.EcsRecovery.GetMembersByIdAsync(amounts.Keys, brCode);
            var rows = members.Where(m => !m.IsInactive).OrderBy(m => m.MemberNo, StringComparer.OrdinalIgnoreCase)
                .Select(m => new EcsSpecimenRow(m.PerNo?.Trim(), m.MemberNo?.Trim(),
                    m.IsOpen ? m.MemberName?.Trim() : $"{m.MemberName?.Trim()} (closed, demand only)", amounts[m.MemId]))
                .ToList();

            var due = master!.DemandDate!.Value.Date;
            var office = (await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(brCode)).GetValueOrDefault(officeId) ?? $"Office {officeId}";
            var society = (await _unitOfWork.General.GetSocietyData(brCode))?.Bank_Name?.Trim();
            var safeOffice = new string(office.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
            bool csv = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
            return new EcsSpecimenFileVM
            {
                FileName = $"Recovery_{safeOffice}_{due:yyyy-MM-dd}.{(csv ? "csv" : "xlsx")}",
                ContentType = csv ? EcsRecoverySheetWriter.CsvContentType : EcsRecoverySheetWriter.XlsxContentType,
                Content = csv
                    ? EcsRecoverySheetWriter.Csv(rows)
                    : EcsRecoverySheetWriter.Xlsx(
                        $"{(string.IsNullOrEmpty(society) ? "" : society + " — ")}{office} — salary recovery for the demand due {due:dd-MM-yyyy}", rows)
            };
        }

        // =====================================================================
        // Upload (spec 13a §3) — nothing is written
        // =====================================================================

        public async Task<EcsSheetPreviewVM> UploadAsync(decimal demandId, decimal officeId, Stream file, string fileName, EcsUserContextVM ctx)
        {
            var brCode = ctx.BrCode;
            var preview = new EcsSheetPreviewVM { FileName = fileName };
            var guard = await CommonGuardsAsync(ctx);
            if (guard != null) { preview.Errors.Add(guard); return preview; }

            var (master, status, _, error) = await LoadOfficeAsync(demandId, officeId, brCode);
            if (error != null) { preview.Errors.Add(error); return preview; }
            if (status!.Is_Recovery_Saved) { preview.Errors.Add("The recovery of this office is already saved."); return preview; }
            if (status.Is_Appropriated) { preview.Errors.Add("The recovery of this office is already appropriated. Delete the appropriation first."); return preview; }

            var (rows, errors) = EcsRecoverySheetReader.Read(file, fileName);
            preview.Errors.AddRange(errors);
            var officeMembers = await _unitOfWork.EcsRecovery.GetOfficeMembersAsync(officeId, brCode);
            preview.Rows = MatchItems(rows.Select(r => new EcsRecoveryItemVM
            {
                RowNo = r.RowNo, EmployeeNo = r.EmployeeNo, MemberNo = r.MemberNo, SheetName = r.SheetName, Amount = r.Amount
            }), officeMembers, master!.Ecs41_Origin=="final");

            preview.SheetTotal = R(rows.Sum(r => r.Amount));
            var matched = preview.Rows.Where(r => r.Status != "Error").ToList();
            if (master!.Ecs41_Origin=="final")
            {
                var lines=await _unitOfWork.EcsRecovery.GetOfficeLinesAsync(demandId,officeId,brCode,false);
                try { await ValidateOfficeAsync(master,officeId,lines,matched.Select(m=>m.MemId),ctx); }
                catch (EcsRecoveryException e) { preview.Errors.Add(e.Message); }
            }
            preview.MatchedCount = matched.Count;
            preview.MatchedTotal = R(matched.Sum(r => r.Amount));
            var stats = await _unitOfWork.EcsRecovery.GetMemberStatsAsync(demandId, brCode, officeId);
            preview.OfficeDemand = R(stats.Sum(s => s.Demand));
            return preview;
        }

        // =====================================================================
        // Delete appropriation (§5)
        // =====================================================================

        public Task<EcsRecoveryResultVM> DeleteAppropriationAsync(decimal demandId, decimal officeId, EcsUserContextVM ctx) =>
            UnappropriateAsync(demandId, officeId, null, ctx);

        /// <summary>
        /// Checker's reject (spec 13a §6): the appropriation is deleted as by the Maker, and the reason is kept on the
        /// office's status row for the Maker to see. The Maker cannot reject their own appropriation unless Admin.
        /// </summary>
        public Task<EcsRecoveryResultVM> RejectAsync(EcsRejectRequestVM request, EcsUserContextVM ctx)
        {
            var reason = (request.Reason ?? "").Trim();
            if (reason.Length == 0) return Task.FromResult(Fail("Enter the reason for rejecting the appropriation."));
            return UnappropriateAsync(request.DemandId, request.OfficeId, reason.Length > 200 ? reason[..200] : reason, ctx);
        }

        private async Task<EcsRecoveryResultVM> UnappropriateAsync(decimal demandId, decimal officeId, string? rejectReason, EcsUserContextVM ctx)
        {
            var guard = await CommonGuardsAsync(ctx);
            if (guard != null) return Fail(guard);

            _unitOfWork.BeginTransaction();
            try
            {
                await LockAsync(ctx);
                var (master, status, _, error) = await LoadOfficeAsync(demandId, officeId, ctx.BrCode);
                if (error != null) { _unitOfWork.RollBack(); return Fail(error); }
                if (!status!.Is_Appropriated) { _unitOfWork.RollBack(); return Fail("The recovery of this office is not appropriated."); }
                if (status.Is_Recovery_Saved) { _unitOfWork.RollBack(); return Fail("The recovery is saved in the ledgers. Delete the saved recovery first."); }
                if (rejectReason != null && IsOwn(status, ctx))
                {
                    _unitOfWork.RollBack();
                    return Fail("You appropriated this recovery, so another user must check it. Use Delete appropriation to withdraw it.");
                }

                var lines = await _unitOfWork.EcsRecovery.GetOfficeLinesAsync(demandId, officeId, ctx.BrCode, forUpdate: true);
                int removed = 0;
                foreach (var l in lines)
                {
                    if (l.Demand_Type is "A" or "B")
                    {
                        l.Is_Active = false;
                        removed++;
                        continue;
                    }
                    EcsDemandAppropriator.ClearCollections(l);
                    l.Recovery_Id = 0;
                    l.Recovery_Date = null;
                    l.Is_Appropriated = false;
                }
                status.Is_Appropriated = false;
                status.Appropriated_By = null;
                status.Appropriated_On = null;
                if (rejectReason != null)
                {
                    status.Rejected_By = ctx.UsrId;
                    status.Rejected_On = DateTime.Now;
                    status.Reject_Reason = rejectReason;
                }
                master!.IsRecoveryAppropriated = false;

                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
                return new EcsRecoveryResultVM
                {
                    Success = true,
                    Message = (rejectReason != null ? "Appropriation rejected; it is back with the Maker" : "Appropriation deleted")
                              + (removed > 0 ? $" ({removed} advance/excess line(s) removed)." : ".")
                };
            }
            catch (Exception ex)
            {
                _unitOfWork.RollBack();
                throw Wrap(ex, "Nothing was deleted.");
            }
        }

        // =====================================================================
        // Save recovery (§6)
        // =====================================================================

        public async Task<EcsRecoveryResultVM> SaveAsync(EcsSaveRecoveryRequestVM request, EcsUserContextVM ctx)
        {
            if (!HasSaveRole(ctx)) return Fail("Only a Checker or Admin can save a recovery.");
            var brCode = ctx.BrCode;
            var guard = await CommonGuardsAsync(ctx);
            if (guard != null) return Fail(guard);

            _unitOfWork.BeginTransaction();
            try
            {
                await LockAsync(ctx);
                var (master, status, statuses, error) = await LoadOfficeAsync(request.DemandId, request.OfficeId, brCode);
                if (error != null) { _unitOfWork.RollBack(); return Fail(error); }
                if (status!.Is_Recovery_Saved) { _unitOfWork.RollBack(); return Fail("The recovery of this office is already saved."); }
                if (IsOwn(status, ctx))
                {
                    _unitOfWork.RollBack();
                    return Fail("You appropriated this recovery. A different Checker or Admin must save it.");
                }

                var alloc = await _unitOfWork.EcsRecovery.CreateIdAllocatorAsync(brCode);
                var zero = alloc.ZeroId;
                var due = master!.DemandDate!.Value.Date;
                var lines = await _unitOfWork.EcsRecovery.GetOfficeLinesAsync(request.DemandId, request.OfficeId, brCode, forUpdate: true);
                var names = await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(brCode);
                var officeName = names.GetValueOrDefault(request.OfficeId) ?? "Office";

                var daily=master.Ecs41_Origin=="final";
                await ValidateOfficeAsync(master,request.OfficeId,lines,lines.Where(l=>l.Total_Collection>0).Select(l=>l.Mem_Id),ctx);
                if (daily && !status.Is_Appropriated && lines.Any(l=>l.Total_Collection!=0))
                    throw new EcsRecoveryException("Unapproved collections cannot be saved.");
                // Not appropriated: allowed only as a nil recovery (§6.4).
                if (!status.Is_Appropriated)
                {
                    if (request.Debits.Any(d => d.Amount != 0))
                    {
                        _unitOfWork.RollBack();
                        return Fail("Appropriate the recovery before saving it. (Save without amounts to record a nil recovery.)");
                    }
                    status.Is_Appropriated = true;
                    master.IsRecoveryAppropriated = statuses!.All(s => s.Is_Appropriated);
                }

                // §6.1 recheck the revised demand (spec 13a §4: as on the recovery date, every head)
                RevisionInputs? inputs = null;
                if (status.Is_Appropriated && lines.Any(l => l.Total_Collection != 0))
                {
                    // Only members who recovered something: a later transaction on anyone else changes nothing.
                    var recovering = lines.Where(l => l.Total_Collection > 0).Select(l => l.Mem_Id).ToHashSet();
                    var recoveryMembers = await _unitOfWork.EcsRecovery.GetMembersByIdAsync(recovering, brCode);
                    var inactive = recoveryMembers.Where(m => m.IsInactive).Select(m => $"Member {m.MemberNo} is inactive.").ToList();
                    if (inactive.Count > 0)
                    {
                        _unitOfWork.RollBack();
                        return Fail("Inactive members cannot receive a pay-office recovery. Reject the appropriation and correct the recovery list.", inactive);
                    }
                    var demandLines = lines.Where(l => IsDemandLine(l) && !l.Stop_Demand && recovering.Contains(l.Mem_Id)).ToList();
                    var advances = lines.Where(l => !l.Stop_Demand && l.Demand_Type == "A" && l.Total_Collection > 0).ToList();
                    inputs = await LoadRevisionInputsAsync(daily ? lines.Where(IsDemandLine).ToList() : demandLines,
                        daily ? recovering : advances.Select(l=>l.Mem_Id),request.DemandId,due,ctx,daily);
                    var changed = new List<string>();
                    var openLoans = inputs.OpenLoans.ToDictionary(l => (l.MemId, l.LoanId));
                    foreach (var advance in advances.GroupBy(l => (l.Mem_Id, l.Loan_Id)))
                    {
                        if (!openLoans.TryGetValue(advance.Key, out var loan)
                            || R(advance.Sum(l => l.Total_Collection)) > R(loan.Disb - loan.PrlColl))
                            changed.Add($"Advance on loan {advance.Key.Loan_Id} of member {advance.Key.Mem_Id}");
                    }
                    foreach (var l in demandLines)
                    {
                        var before = EcsDemandAppropriator.RevisedFigures(l);
                        ReviseLine(l, inputs);
                        if (!before.Zip(EcsDemandAppropriator.RevisedFigures(l)).All(p => Math.Abs(p.First - p.Second) < Tolerance))
                            changed.Add(l.Demand_Type == "L" ? $"Loan id {l.Loan_Id} of member id {l.Mem_Id}" : $"{l.Demand_Type} line of member id {l.Mem_Id}");
                    }
                    if (changed.Count > 0)
                    {
                        _unitOfWork.RollBack();
                        return Fail("The ledgers have changed since the recovery was appropriated. Delete the appropriation and appropriate again.",
                            changed.Take(20).ToList());
                    }
                }

                if (daily)
                {
                    inputs ??= await LoadRevisionInputsAsync(lines.Where(IsDemandLine).ToList(),[],request.DemandId,due,ctx,true);
                    await RecheckSplitAsync(lines,inputs,brCode,zero);
                    await CheckMappingsAsync(lines,brCode);
                    Interest.Stage(inputs.Results);
                }
                var collected = lines.Where(l => !l.Stop_Demand && l.Total_Collection > 0).ToList();
                double total = R(collected.Sum(l => l.Total_Collection));
                var debits = request.Debits.Where(d => d.LedId != 0 || d.Amount != 0).ToList();

                if (total <= 0)
                {
                    if (debits.Any(d => d.Amount != 0))
                    {
                        _unitOfWork.RollBack();
                        return Fail("Nothing was recovered from this office, so no remittance amount can be entered.");
                    }
                    MarkSaved(lines, status, statuses!, master, zero, ctx.CurrentDate);
                    await _unitOfWork.CompleteAsync();
                    _unitOfWork.CommitTransaction();
                    return new EcsRecoveryResultVM { Success = true, Message = $"Nil recovery of {officeName} saved." };
                }

                // --- debit (remittance) lines ---
                var ledgers = (await _unitOfWork.EcsRecovery.GetLedgersAsync(brCode)).ToDictionary(l => l.LedId);
                var reasons = new List<string>();
                if (debits.Count == 0) reasons.Add("Enter the ledger the remittance was received in.");
                foreach (var d in debits)
                {
                    if (!ledgers.TryGetValue(d.LedId, out var led)) { reasons.Add($"Remittance ledger {d.LedId} is not an active ledger of this branch."); continue; }
                    if (!double.IsFinite(d.Amount) || d.Amount <= 0 || R(d.Amount) != d.Amount)
                        reasons.Add($"{led.LedName}: enter a positive amount in whole paise.");
                    if (led.IsBank && string.IsNullOrWhiteSpace(d.ChequeNo)) reasons.Add($"{led.LedName}: enter the cheque / reference no.");
                }
                if (Math.Abs(R(debits.Sum(d => d.Amount)) - total) > Tolerance)
                    reasons.Add($"The remittance ({R(debits.Sum(d => d.Amount)):N2}) must equal the appropriated recovery ({total:N2}).");

                // --- credit ledgers ---
                var loanIds = collected.Where(l => l.Demand_Type is "L" or "A").Select(l => l.Loan_Id).Distinct().ToList();
                var loans = await _unitOfWork.EcsRecovery.GetLoansAsync(loanIds, brCode);
                var schemes = await _unitOfWork.EcsRecovery.GetSchemesAsync(loans.Values.Select(l => l.SchemeId), brCode);
                var depositLedgers = await _unitOfWork.EcsRecovery.GetDepositLedgersAsync(brCode);
                var rdLedgers = await _unitOfWork.EcsRdReceipt.GetRdLedgersAsync(collected.Where(l => l.Demand_Type == "R").Select(l => l.TD_Id), brCode);
                var lastLoanDates = await _unitOfWork.EcsRecovery.GetLastLoanTrnDatesAsync(loanIds, brCode);

                var credits = new Dictionary<decimal, double>();
                void Credit(decimal ledId, double amount, string what)
                {
                    if (amount <= 0) return;
                    if (ledId == 0 || ledId == zero || !ledgers.ContainsKey(ledId)) { reasons.Add($"{what} has no valid ledger."); return; }
                    credits[ledId] = R(credits.GetValueOrDefault(ledId) + amount);
                }
                void CreditSuspense(decimal ledId, int type, double amount, decimal memId)
                {
                    if (amount <= 0) return;
                    string head = type == 1 ? "debtor" : "creditor";
                    if (ledgers.GetValueOrDefault(ledId)?.SuspenseType != type)
                        reasons.Add($"Member {memId}: ledger {ledId} is not mapped as a suspense {head} in this branch.");
                    else
                        Credit(ledId, amount, $"Member {memId} suspense {head} ledger {ledId}");
                }
                foreach (var l in collected)
                {
                    switch (l.Demand_Type)
                    {
                        case "L":
                        case "A":
                            if (!loans.TryGetValue(l.Loan_Id, out var ln) || !schemes.TryGetValue(ln.SchemeId, out var s))
                            {
                                reasons.Add($"Loan id {l.Loan_Id}: loan or scheme not found.");
                                break;
                            }
                            Credit(s.PILed_Id, l.loan_PI_Arrear_Collection + l.Loan_PI_Current_Collection, $"Scheme {s.Scheme_Name} penal interest");
                            Credit(s.IntLed_Id, l.Loan_Int_Arrear_Collection + l.Loan_Int_Current_Collection, $"Scheme {s.Scheme_Name} interest");
                            Credit(s.PrlLed_Id, l.Loan_Prl_Arrear_Collection + l.Loan_Prl_Current_Collection, $"Scheme {s.Scheme_Name} principal");
                            break;
                        case "D":
                            var (depLed, depPiLed) = depositLedgers.GetValueOrDefault(l.Deposit_Id);
                            Credit(depLed, l.Deposit_Arrear_Collection + l.Deposit_Current_Collection, $"Deposit {l.Deposit_Id}");
                            Credit(depPiLed, l.Deposit_Arrear_PI_Collection + l.Deposit_Current_PI_Collection, $"Deposit {l.Deposit_Id} penal interest");
                            break;
                        case "S":
                            CreditSuspense(l.Debtor_Led_Id, 1, l.Debtor_Total_Collection, l.Mem_Id);
                            break;
                        case "B":
                            CreditSuspense(l.Creditor_Led_Id, 2, l.Creditor_Collection, l.Mem_Id);
                            break;
                        case "R":
                            var rd = rdLedgers.GetValueOrDefault(l.TD_Id);
                            Credit(rd.LedId, l.RD_Receipt, $"RD {l.TD_Id} instalment");
                            Credit(rd.PiLedId, l.RD_PI_Receipt, $"RD {l.TD_Id} penal interest");
                            break;
                    }
                }
                if (reasons.Count == 0 && Math.Abs(R(credits.Values.Sum()) - total) > Tolerance)
                    reasons.Add($"The receipts ({R(credits.Values.Sum()):N2}) do not add up to the recovery ({total:N2}).");
                if (reasons.Count > 0)
                {
                    _unitOfWork.RollBack();
                    return Fail("The recovery cannot be saved.", reasons.Distinct().ToList());
                }

                // --- build (§6.2, §6.3) ---
                await alloc.PrimeSerialsAsync(loanIds, collected.Select(l => l.Mem_Id), collected.Where(l => l.Demand_Type == "R").Select(l => l.TD_Id));
                var (rptSlNo, pmtSlNo) = await _unitOfWork.EcsLoanDisbursement.GetNextVoucherSlNosAsync(ctx.YrId, brCode);
                var vocId = alloc.NextVocId();
                var day = ctx.CurrentDate.Date;
                var narration = Trunc($"{officeName} Factory recovery {due:MMM yyyy}", 100);
                var p = new EcsRecoverySavePosting
                {
                    Voucher = new Fin_Voucher
                    {
                        Voc_Id = vocId,
                        Voc_SlNo = 0,
                        Voc_Date = day,
                        Voc_Type = VocTypeAdjustment,
                        Voc_Mode = "",
                        Voc_Rpt_SlNo = rptSlNo,
                        Voc_Rpt_No = $"AR/{rptSlNo}",
                        Voc_Rpt_Mode = "AR",
                        Voc_Pmt_SlNo = pmtSlNo,
                        Voc_Pmt_No = $"VR/{pmtSlNo}",
                        Voc_Pmt_Mode = "VR",
                        Voc_No = $"VR/{pmtSlNo}-AR/{rptSlNo}",
                        Voc_Amt = total,
                        Voc_Narration = narration,
                        Voc_Bus = true,
                        Voc_Delete = false,
                        Mem_Id = zero,
                        Usr_Id = ctx.UsrId,
                        Yr_Id = ctx.YrId,
                        BrCode = brCode,
                        Voc_Status = "V"
                    }
                };

                void RecordLedgers(string kind, decimal trnId, decimal principal, decimal interest, decimal penal) =>
                    p.ReceiptLedgers.Add(new Ecs_Recovery_Receipt_Ledgers
                    {
                        BrCode = brCode, Voc_Id = vocId, Receipt_Kind = kind, Trn_Id = trnId,
                        Principal_Led_Id = principal, Interest_Led_Id = interest, Penal_Led_Id = penal
                    });

                Fin_Voucher_Trn VocLine(decimal ledId, double rpt, double pmt) => new()
                {
                    Voc_Trn_Id = alloc.NextVocTrnId(),
                    Voc_Id = vocId,
                    Led_Id = ledId,
                    Voc_Rpt = R(rpt),
                    Voc_Pmt = R(pmt),
                    Voc_Trn_Type = VocTrnTypeAdjustment,
                    Voc_Narr = narration,
                    Voc_Cash_Adj_Id = 0,
                    FinVocTr_Delete = false,
                    Status = "",
                    Description = "",
                    Mem_Id = zero,
                    Loan_Id = zero,
                    Usr_Id = ctx.UsrId,
                    Yr_Id = ctx.YrId,
                    BrCode = brCode,
                    Voc_Status = "V"
                };

                foreach (var d in debits)
                {
                    p.VoucherTrns.Add(VocLine(d.LedId, 0, d.Amount));
                    if (!ledgers[d.LedId].IsBank) continue;
                    p.BankRows.Add(new Fin_Voucher_Bank
                    {
                        Fvb_Id = alloc.NextFvbId(),
                        Fvb_Date = day,
                        Mem_Id = zero,
                        Fvb_Bank_Mode = "O",
                        Fvb_Bank_Name = string.IsNullOrWhiteSpace(d.BankName) ? ledgers[d.LedId].LedName : d.BankName.Trim(),
                        Voc_Id = vocId,
                        Led_Id = d.LedId,
                        Fvb_Amount = R(d.Amount),
                        Fvb_Cheque_No = d.ChequeNo?.Trim(),
                        Fvb_Cheque_Date = d.ChequeDate?.Date ?? day,
                        Fvb_Real_Amount = 0,
                        Fvb_Cheque_Return = false,
                        Fvb_Return_Voc_Id = zero,
                        Fvb_Delete = false,
                        Usr_Id = ctx.UsrId,
                        Yr_Id = ctx.YrId,
                        BrCode = brCode,
                        Voc_Status = "V"
                    });
                }
                foreach (var c in credits.OrderBy(c => c.Key)) p.VoucherTrns.Add(VocLine(c.Key, c.Value, 0));

                foreach (var l in collected)
                {
                    switch (l.Demand_Type)
                    {
                        case "L":
                        case "A":
                            var ln = loans[l.Loan_Id];
                            // Spec 13a §5.1: an L line's receipt carries the fresh accrual of the revised demand and its
                            // dates; an A (advance) line is principal only and leaves the loan's calculation dates alone.
                            var fresh = l.Demand_Type == "L" ? inputs?.Fresh.GetValueOrDefault(l.Loan_Id) : null;
                            var date = inputs?.Receipts.GetValueOrDefault(l.Loan_Id)?.Date.ToDateTime(TimeOnly.MinValue) ?? fresh?.ReceiptDate
                                       ?? ReceiptDate(due, ln.SanDate, lastLoanDates.TryGetValue(l.Loan_Id, out var last) ? last : null);
                            var loanTrnId = alloc.NextLoanTrnId();
                            var scheme = schemes[ln.SchemeId];
                            RecordLedgers("L", loanTrnId, scheme.PrlLed_Id, scheme.IntLed_Id, scheme.PILed_Id);
                            p.LoanTrns.Add(new Loan_Trn
                            {
                                IntCalc_Amt = fresh?.Interest ?? 0,
                                IntCalc_Date = fresh?.IntCalcDate,
                                PICalc_Amt = fresh?.Penal ?? 0,
                                PICalc_Date = fresh?.PICalcDate,
                                Trn_Id = loanTrnId,
                                Loan_Id = l.Loan_Id,
                                Demand_Id = request.DemandId,
                                Trn_Status = "R",
                                Trn_Date = date,
                                PIColl_Amt = R(l.loan_PI_Arrear_Collection + l.Loan_PI_Current_Collection),
                                IntColl_Amt = R(l.Loan_Int_Arrear_Collection + l.Loan_Int_Current_Collection),
                                PrlColl_Amt = R(l.Loan_Prl_Arrear_Collection + l.Loan_Prl_Current_Collection),
                                Trn_SlNo = alloc.NextLoanTrnSlNo(l.Loan_Id),
                                TrnTr_Oe = false,
                                TrnTr_Delete = false,
                                Voc_Id = vocId,
                                Usr_Id = ctx.UsrId,
                                Yr_Id = ctx.YrId,
                                BrCode = brCode,
                                Voc_Status = "V"
                            });
                            break;
                        case "D":
                            var depositTrnId = alloc.NextDepositTrnId();
                            var dep = depositLedgers[l.Deposit_Id];
                            RecordLedgers("D", depositTrnId, dep.LedId, 0, dep.PiLedId);
                            p.DepositTrns.Add(new Deposit_Trn
                            {
                                Trn_Id = depositTrnId,
                                Deposit_Id = l.Deposit_Id,
                                Mem_Id = l.Mem_Id,
                                Demand_Id = request.DemandId,
                                Status = "",
                                Trn_Date = due,
                                Receipt_Amount = R(l.Deposit_Arrear_Collection + l.Deposit_Current_Collection),
                                Penal_Interest_Received_Amount = R(l.Deposit_Arrear_PI_Collection + l.Deposit_Current_PI_Collection),
                                Is_Opening_Entry = false,
                                Is_Active = true,
                                Trn_SlNo = alloc.NextDepositTrnSlNo(l.Mem_Id, l.Deposit_Id),
                                Voc_Id = vocId,
                                Usr_Id = ctx.UsrId,
                                Yr_Id = ctx.YrId,
                                BrCode = brCode
                            });
                            break;
                        case "S":
                            p.MemTrns.Add(MemTrn(1, l.Mem_Id, l.Debtor_Led_Id, due, l.Debtor_Total_Collection, vocId, zero, alloc, ctx));
                            break;
                        case "B":
                            p.MemTrns.Add(MemTrn(2, l.Mem_Id, l.Creditor_Led_Id, due, l.Creditor_Collection, vocId, zero, alloc, ctx));
                            break;
                        case "R":
                            int inst = l.RD_Instalment2 > 0 ? l.RD_Instalment2 : (int)Math.Round(l.RD_Instalment, MidpointRounding.AwayFromZero);
                            var rdTrnId = alloc.NextRdTrnId();
                            var rd = rdLedgers[l.TD_Id];
                            RecordLedgers("R", rdTrnId, rd.LedId, 0, rd.PiLedId);
                            p.RdTrns.Add(new TermDeposit_Trn
                            {
                                TDTrn_Id = rdTrnId,
                                Trn_Date = due,
                                TD_Id = l.TD_Id,
                                DepositReceiptAmount = R(l.RD_Receipt),
                                PenalReceivedAmount = R(l.RD_PI_Receipt),
                                NoOfInstalments = inst > 0 ? (int)Math.Round(l.RD_Receipt / inst) : 0,
                                InstalmentAmount = inst,
                                Demand_Id = request.DemandId,
                                TDCalc_Id = 0,
                                TD_OE = false,
                                TD_Delete = false,
                                Trn_SlNo = alloc.NextRdTrnSlNo(l.TD_Id),
                                Voc_Id = vocId,
                                Usr_Id = ctx.UsrId,
                                Yr_Id = ctx.YrId,
                                BrCode = brCode,
                                Voc_Status = "V"
                            });
                            break;
                    }
                }

                if (daily) await PostDailyAsync(p,inputs!,alloc,ctx);
                else await _unitOfWork.EcsRecovery.AddSaveAsync(p);
                MarkSaved(lines, status, statuses!, master, vocId, ctx.CurrentDate);

                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
                return new EcsRecoveryResultVM
                {
                    Success = true,
                    VocNo = p.Voucher.Voc_No,
                    PostedVoucherId = vocId,
                    Message = $"Recovery of {officeName} saved: {total:N2}, voucher {p.Voucher.Voc_No} "
                              + $"({p.LoanTrns.Count(t=>t.Trn_Status=="R")} loan, {p.DepositTrns.Count} deposit, {p.MemTrns.Count} member and {p.RdTrns.Count} RD receipts)."
                };
            }
            catch (Exception ex)
            {
                _unitOfWork.RollBack();
                throw Wrap(ex, "Nothing was saved.");
            }
        }

        private static Mem_Trn MemTrn(byte type, decimal memId, decimal ledId, DateTime date, double amount, decimal vocId,
            decimal zero, EcsRecoveryIdAllocator alloc, EcsUserContextVM ctx) => new()
        {
            Mem_Trn_Id = alloc.NextMemTrnId(),
            Trn_Type = type,
            Mem_Id = memId,
            Led_Id = ledId,
            Trn_Date = date,
            Rpt_Amt = R(amount),
            Pmt_Amt = 0,
            MemTrn_OE = false,
            MemTrn_Delete = false,
            Voc_Id = vocId,
            Usr_Id = ctx.UsrId,
            Yr_Id = ctx.YrId,
            Trn_SlNo = alloc.NextMemTrnSlNo(memId, type, ledId),
            Status = "",
            PbleMaster_Id = zero,
            Acc_Id = zero,
            BrCode = ctx.BrCode,
            Voc_Status = "V"
        };

        private static void MarkSaved(List<Mem_Demand> lines, Mem_Demand_Status status, List<Mem_Demand_Status> statuses,
            Mem_Demand_Master master, decimal vocId, DateTime applicationDate)
        {
            var day = DateOnly.FromDateTime(applicationDate.Date);
            foreach (var l in lines.Where(l => !l.Stop_Demand))
            {
                l.Voc_Id = vocId;
                l.Is_Recovery_Saved = true;
                if (l.Is_Appropriated) l.Recovery_Date = day;   // spec 13a §5: the application date
            }
            status.Is_Recovery_Saved = true;
            status.Voc_Id = vocId;
            master.IsRecoveryUpdated = statuses.All(s => s.Is_Recovery_Saved);
        }

        // =====================================================================
        // Delete saved recovery (§7)
        // =====================================================================

        public async Task<EcsRecoveryResultVM> DeleteSavedAsync(decimal demandId, decimal officeId, EcsUserContextVM ctx)
        {
            var brCode = ctx.BrCode;
            var guard = await CommonGuardsAsync(ctx);
            if (guard != null) return Fail(guard);

            _unitOfWork.BeginTransaction();
            try
            {
                await LockAsync(ctx);
                var (master, status, _, error) = await LoadOfficeAsync(demandId, officeId, brCode);
                if (error != null) { _unitOfWork.RollBack(); return Fail(error); }
                if (!status!.Is_Recovery_Saved) { _unitOfWork.RollBack(); return Fail("The recovery of this office is not saved."); }

                var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(brCode, 1000);
                if (await Interest.LaterCloseAsync(brCode,DateOnly.FromDateTime(master!.DemandDate!.Value)))
                    throw new EcsRecoveryException("A subsequent close or posted 41a receipt requires an authorised correction.");
                var blockers = await DeleteSavedBlockersAsync(master!, status, masters, brCode);
                if (blockers.Count > 0)
                {
                    _unitOfWork.RollBack();
                    return Fail("The saved recovery cannot be deleted.", blockers);
                }

                decimal zero = decimal.TryParse(brCode + "0000000", out var z) ? z : 0;
                var vocId = status.Voc_Id;
                int rows = 0;
                if (vocId != 0 && vocId != zero)
                {
                    var r = await _unitOfWork.EcsRecovery.GetReceiptsForUpdateAsync(vocId, brCode);
                    if (await Interest.DependsOnAsync(brCode,r))
                        throw new EcsRecoveryException("A linked settlement or closed accrual requires an authorised correction.");
                    foreach (var v in r.Vouchers) v.Voc_Delete = true;
                    foreach (var t in r.VoucherTrns) t.FinVocTr_Delete = true;
                    foreach (var b in r.BankRows) b.Fvb_Delete = true;
                    foreach (var t in r.LoanTrns) t.TrnTr_Delete = true;
                    foreach (var t in r.DepositTrns) t.Is_Active = false;
                    foreach (var t in r.MemTrns) t.MemTrn_Delete = true;
                    foreach (var t in r.RdTrns) t.TD_Delete = true;
                    rows = r.LoanTrns.Count + r.DepositTrns.Count + r.MemTrns.Count + r.RdTrns.Count;
                }

                foreach (var l in await _unitOfWork.EcsRecovery.GetOfficeLinesAsync(demandId, officeId, brCode, forUpdate: true))
                {
                    l.Voc_Id = zero;
                    l.Is_Recovery_Saved = false;
                }
                status.Is_Recovery_Saved = false;
                status.Voc_Id = zero;
                master!.IsRecoveryUpdated = false;

                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
                return new EcsRecoveryResultVM
                {
                    Success = true,
                    Message = $"Saved recovery deleted ({rows} receipt row(s) reversed). The appropriation remains."
                };
            }
            catch (Exception ex)
            {
                _unitOfWork.RollBack();
                throw Wrap(ex, "Nothing was deleted.");
            }
        }

        private async Task<List<string>> DeleteSavedBlockersAsync(Mem_Demand_Master master, Mem_Demand_Status status,
            List<Mem_Demand_Master> liveMasters, string brCode)
        {
            var reasons = new List<string>();
            var later = liveMasters.Where(m => m.DemandDate > master.DemandDate).OrderBy(m => m.DemandDate).FirstOrDefault();
            if (later != null)
                reasons.Add($"The demand for {later.DemandDate:dd-MM-yyyy} is already calculated. Delete it first.");
            decimal zero = decimal.TryParse(brCode + "0000000", out var z) ? z : 0;
            if (status.Voc_Id != 0 && status.Voc_Id != zero)
            {
                var trns = await _unitOfWork.EcsRecovery.GetLaterTransactionsAsync(status.Voc_Id, brCode);
                if (trns.Count > 0)
                {
                    reasons.Add($"{trns.Count} account(s) have transactions after this recovery:");
                    reasons.AddRange(trns.Take(20));
                    if (trns.Count > 20) reasons.Add($"…and {trns.Count - 20} more.");
                }
            }
            return reasons;
        }

        // =====================================================================
        // Recovery refund (§16)
        // =====================================================================

        private sealed class RefundContext
        {
            public Mem_Demand_Master Master { get; set; } = null!;
            public Mem_Demand_Status? Status { get; set; }
            public EcsRecoveryMemberRow Member { get; set; } = null!;
            public EcsRecoveryReceipts Receipts { get; set; } = new();
            public decimal VocId { get; set; }
            public decimal ExcessLedId { get; set; }
            public List<string> Blockers { get; } = new();
        }

        /// <summary>Loads a member's saved recovery for a demand and everything that stops a refund.</summary>
        private async Task<(RefundContext? rc, string? error)> LoadRefundAsync(decimal demandId, Func<EcsRecoveryMemberRow, bool> match, string brCode)
        {
            var masters = await _unitOfWork.EcsDemand.GetLiveMastersAsync(brCode, 1000);
            var master = await _unitOfWork.EcsDemand.GetMasterForUpdateAsync(demandId, brCode);
            if (master?.DemandDate == null || !master.IsDemandUpdated) return (null, "The demand no longer exists or is not posted.");
            var member = (await _unitOfWork.EcsRecovery.GetBranchMembersAsync(brCode)).FirstOrDefault(match);
            if (member == null) return (null, "No open member with that number in this branch.");

            var rc = new RefundContext { Master = master, Member = member };
            var (_, status, _, error) = await LoadOfficeAsync(demandId, member.OfficeId, brCode);
            if (error != null) { rc.Blockers.Add(error); return (rc, null); }
            rc.Status = status!;
            decimal zero = decimal.TryParse(brCode + "0000000", out var z) ? z : 0;
            if (!rc.Status.Is_Recovery_Saved) { rc.Blockers.Add("The recovery of the member's pay office is not saved yet."); return (rc, null); }
            rc.VocId = rc.Status.Voc_Id;
            if (rc.VocId == 0 || rc.VocId == zero) { rc.Blockers.Add("The office's recovery was saved as a nil recovery; there is nothing to refund."); return (rc, null); }

            rc.Receipts = await _unitOfWork.EcsRecovery.GetMemberReceiptsForUpdateAsync(rc.VocId, member.MemId, brCode);
            var later = masters.Where(m => m.DemandDate > master.DemandDate).OrderBy(m => m.DemandDate).FirstOrDefault();
            if (later != null) rc.Blockers.Add($"The demand for {later.DemandDate:dd-MM-yyyy} is already calculated; its arrears assume these receipts.");
            var trns = await _unitOfWork.EcsRecovery.GetLaterMemberTransactionsAsync(rc.VocId, member.MemId, brCode);
            if (trns.Count > 0) rc.Blockers.Add("These accounts have transactions after the recovery: " + string.Join(", ", trns));
            rc.ExcessLedId = (await _unitOfWork.EcsRecovery.GetPrioritiesAsync(brCode))
                .FirstOrDefault(p => (p.PriorityType ?? "").Trim().ToUpperInvariant() == "DBY")?.PriorityLed_Id ?? 0;
            if (rc.ExcessLedId == 0 || rc.ExcessLedId == zero) rc.Blockers.Add("No DBY (excess recovery) ledger is set in the collection priority.");
            else if (!(await _unitOfWork.EcsRecovery.GetLedgersAsync(brCode)).Any(l => l.LedId == rc.ExcessLedId && l.SuspenseType == 2))
                rc.Blockers.Add($"Excess ledger {rc.ExcessLedId} must be an active branch ledger mapped as a suspense creditor.");
            return (rc, null);
        }

        private static Func<EcsRecoveryMemberRow, bool> MatchMember(string key)
        {
            var k = (key ?? "").Trim();
            return m => string.Equals((m.MemberNo ?? "").Trim(), k, StringComparison.OrdinalIgnoreCase)
                        || string.Equals((m.PerNo ?? "").Trim(), k, StringComparison.OrdinalIgnoreCase);
        }

        public async Task<EcsRefundVM?> GetRefundAsync(decimal demandId, string memberNo, EcsUserContextVM ctx)
        {
            var brCode = ctx.BrCode;
            var (rc, error) = await LoadRefundAsync(demandId, MatchMember(memberNo), brCode);
            if (rc == null) return error == null ? null : new EcsRefundVM { DemandId = demandId, BlockedReasons = { error } };

            var names = await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(brCode);
            var vm = new EcsRefundVM
            {
                DemandId = demandId,
                DueDate = rc.Master.DemandDate!.Value.Date,
                MemId = rc.Member.MemId,
                MemberNo = rc.Member.MemberNo,
                PerNo = rc.Member.PerNo,
                MemberName = rc.Member.MemberName,
                OfficeName = names.GetValueOrDefault(rc.Member.OfficeId),
                VocNo = rc.Receipts.Vouchers.FirstOrDefault()?.Voc_No,
                BlockedReasons = rc.Blockers.ToList()
            };
            if (rc.ExcessLedId != 0)
                vm.ExcessLedgerName = (await _unitOfWork.EcsRecovery.GetLedgersAsync(brCode)).FirstOrDefault(l => l.LedId == rc.ExcessLedId)?.LedName;

            var loanLabels = await _unitOfWork.EcsRecovery.GetLoanLabelsAsync(rc.Receipts.LoanTrns.Select(t => t.Loan_Id), brCode);
            var depNames = await _unitOfWork.EcsRecovery.GetDepositNamesAsync(brCode);
            var rdNos = await _unitOfWork.EcsRecovery.GetRdNosAsync(rc.Receipts.RdTrns.Select(t => t.TD_Id), brCode);
            foreach (var t in rc.Receipts.LoanTrns.Where(t => t.PrlColl_Amt + t.IntColl_Amt + t.PIColl_Amt > 0))
                vm.Lines.Add(new EcsRefundLineVM { Kind = "L", TrnId = t.Trn_Id, Account = loanLabels.GetValueOrDefault(t.Loan_Id) ?? $"Loan id {t.Loan_Id}",
                                                   Principal = t.PrlColl_Amt, Interest = t.IntColl_Amt, Penal = t.PIColl_Amt });
            foreach (var t in rc.Receipts.DepositTrns.Where(t => t.Receipt_Amount + t.Penal_Interest_Received_Amount > 0))
                vm.Lines.Add(new EcsRefundLineVM { Kind = "D", TrnId = t.Trn_Id, Account = depNames.GetValueOrDefault(t.Deposit_Id) ?? $"Deposit {t.Deposit_Id}",
                                                   Principal = t.Receipt_Amount, Penal = t.Penal_Interest_Received_Amount });
            foreach (var t in rc.Receipts.RdTrns.Where(t => t.DepositReceiptAmount + t.PenalReceivedAmount > 0))
                vm.Lines.Add(new EcsRefundLineVM { Kind = "R", TrnId = t.TDTrn_Id, Account = rdNos.GetValueOrDefault(t.TD_Id) ?? $"RD id {t.TD_Id}",
                                                   Principal = t.DepositReceiptAmount, Penal = t.PenalReceivedAmount });

            var lines = await _unitOfWork.EcsRecovery.GetMemberLinesAsync(demandId, rc.Member.MemId, brCode, forUpdate: false);
            vm.Excess = R(lines.Where(l => l.Demand_Type == "B").Sum(l => l.Creditor_Collection));
            if (vm.Lines.Count == 0 && vm.BlockedReasons.Count == 0) vm.BlockedReasons.Add("The member has no loan, deposit or RD receipt in this recovery.");
            vm.CanRefund = vm.BlockedReasons.Count == 0;
            return vm;
        }

        public async Task<EcsRecoveryResultVM> RefundAsync(EcsRefundRequestVM request, EcsUserContextVM ctx)
        {
            var brCode = ctx.BrCode;
            var guard = await CommonGuardsAsync(ctx);
            if (guard != null) return Fail(guard);

            _unitOfWork.BeginTransaction();
            try
            {
                await LockAsync(ctx);
                var (rc, error) = await LoadRefundAsync(request.DemandId, m => m.MemId == request.MemId, brCode);
                if (rc == null) { _unitOfWork.RollBack(); return Fail(error ?? "The member was not found."); }
                if (await Interest.LaterCloseAsync(brCode,DateOnly.FromDateTime(rc.Master.DemandDate!.Value)) ||
                    await Interest.DependsOnAsync(brCode,rc.Receipts))
                    throw new EcsRecoveryException("Reconcile daily loan settlements and subsequent closes through an authorised correction before refund.");
                if (rc.Blockers.Count > 0) { _unitOfWork.RollBack(); return Fail("The recovery cannot be refunded.", rc.Blockers); }

                var reasons = new List<string>();
                var wanted = request.Lines.Where(l => l.Principal != 0 || l.Interest != 0 || l.Penal != 0).ToList();
                if (wanted.Count == 0) { _unitOfWork.RollBack(); return Fail("Enter the amount to refund."); }
                if (wanted.DistinctBy(l => (l.Kind, l.TrnId)).Count() != wanted.Count)
                {
                    _unitOfWork.RollBack();
                    return Fail("Enter each receipt only once in the refund.");
                }
                bool Bad(double asked, double have) => !double.IsFinite(asked) || asked < 0 || R(asked) != asked || asked > R(have);

                // ----- check every amount against its receipt -----
                foreach (var w in wanted)
                {
                    switch (w.Kind)
                    {
                        case "L":
                            var lt = rc.Receipts.LoanTrns.FirstOrDefault(t => t.Trn_Id == w.TrnId);
                            if (lt == null) reasons.Add("A loan receipt is not part of this recovery.");
                            else if (Bad(w.Principal, lt.PrlColl_Amt) || Bad(w.Interest, lt.IntColl_Amt) || Bad(w.Penal, lt.PIColl_Amt))
                                reasons.Add($"{w.Account ?? "Loan"}: the refund cannot exceed what was recovered.");
                            break;
                        case "D":
                            var dt = rc.Receipts.DepositTrns.FirstOrDefault(t => t.Trn_Id == w.TrnId);
                            if (dt == null) reasons.Add("A deposit receipt is not part of this recovery.");
                            else if (w.Interest != 0 || Bad(w.Principal, dt.Receipt_Amount) || Bad(w.Penal, dt.Penal_Interest_Received_Amount))
                                reasons.Add($"{w.Account ?? "Deposit"}: the refund cannot exceed what was recovered.");
                            break;
                        case "R":
                            var rt = rc.Receipts.RdTrns.FirstOrDefault(t => t.TDTrn_Id == w.TrnId);
                            if (rt == null) reasons.Add("An RD receipt is not part of this recovery.");
                            else if (w.Interest != 0 || Bad(w.Principal, rt.DepositReceiptAmount) || Bad(w.Penal, rt.PenalReceivedAmount))
                                reasons.Add($"{w.Account ?? "RD"}: the refund cannot exceed what was recovered.");
                            break;
                        default:
                            reasons.Add("Unknown receipt kind.");
                            break;
                    }
                }
                if (reasons.Count > 0) { _unitOfWork.RollBack(); return Fail("The refund cannot be saved.", reasons.Distinct().ToList()); }

                // ----- ledgers to take the refund off -----
                var postedLedgers = (await _unitOfWork.EcsRecovery.GetReceiptLedgersAsync(rc.VocId, brCode))
                    .ToDictionary(r => (r.Receipt_Kind, r.Trn_Id), r => (Principal: r.Principal_Led_Id, Interest: r.Interest_Led_Id, Penal: r.Penal_Led_Id));
                if (postedLedgers.Count == 0)
                {
                    var legacy = await GetLegacyRefundLedgersAsync(rc.VocId, brCode);
                    if (legacy == null)
                    {
                        _unitOfWork.RollBack();
                        return Fail($"The historical receipt ledgers do not reconcile to voucher {rc.VocId}. Review its credits before refunding.");
                    }
                    postedLedgers = legacy;
                }
                var debitOff = new Dictionary<decimal, double>();   // ledger -> receipt credit to remove
                void Off(decimal ledId, double amount)
                {
                    if (amount <= 0) return;
                    debitOff[ledId] = R(debitOff.GetValueOrDefault(ledId) + amount);
                }

                var lines = await _unitOfWork.EcsRecovery.GetMemberLinesAsync(request.DemandId, rc.Member.MemId, brCode, forUpdate: true);
                double total = 0;
                foreach (var w in wanted)
                {
                    double p = R(w.Principal), i = R(w.Interest), pi = R(w.Penal);
                    if (!postedLedgers.TryGetValue((w.Kind, w.TrnId), out var ledger))
                    {
                        reasons.Add($"Receipt {w.Kind} {w.TrnId} has no posted ledger record.");
                        continue;
                    }
                    Off(ledger.Principal, p);
                    Off(ledger.Interest, i);
                    Off(ledger.Penal, pi);
                    switch (w.Kind)
                    {
                        case "L":
                            var lt = rc.Receipts.LoanTrns.First(t => t.Trn_Id == w.TrnId);
                            lt.PrlColl_Amt = R(lt.PrlColl_Amt - p);
                            lt.IntColl_Amt = R(lt.IntColl_Amt - i);
                            lt.PIColl_Amt = R(lt.PIColl_Amt - pi);
                            var ll = lines.FirstOrDefault(l => l.Demand_Type is "L" or "A" && l.Loan_Id == lt.Loan_Id);
                            if (ll != null)
                            {
                                (ll.Loan_Prl_Current_Collection, ll.Loan_Prl_Arrear_Collection) = Unwind(ll.Loan_Prl_Current_Collection, ll.Loan_Prl_Arrear_Collection, p);
                                (ll.Loan_Int_Current_Collection, ll.Loan_Int_Arrear_Collection) = Unwind(ll.Loan_Int_Current_Collection, ll.Loan_Int_Arrear_Collection, i);
                                (ll.Loan_PI_Current_Collection, ll.loan_PI_Arrear_Collection) = Unwind(ll.Loan_PI_Current_Collection, ll.loan_PI_Arrear_Collection, pi);
                                EcsDemandAppropriator.Total(ll);
                            }
                            break;
                        case "D":
                            var dt = rc.Receipts.DepositTrns.First(t => t.Trn_Id == w.TrnId);
                            dt.Receipt_Amount = R(dt.Receipt_Amount - p);
                            dt.Penal_Interest_Received_Amount = R(dt.Penal_Interest_Received_Amount - pi);
                            var dl = lines.FirstOrDefault(l => l.Demand_Type == "D" && l.Deposit_Id == dt.Deposit_Id);
                            if (dl != null)
                            {
                                (dl.Deposit_Current_Collection, dl.Deposit_Arrear_Collection) = Unwind(dl.Deposit_Current_Collection, dl.Deposit_Arrear_Collection, p);
                                (dl.Deposit_Current_PI_Collection, dl.Deposit_Arrear_PI_Collection) = Unwind(dl.Deposit_Current_PI_Collection, dl.Deposit_Arrear_PI_Collection, pi);
                                EcsDemandAppropriator.Total(dl);
                            }
                            break;
                        case "R":
                            var rt = rc.Receipts.RdTrns.First(t => t.TDTrn_Id == w.TrnId);
                            rt.DepositReceiptAmount = R(rt.DepositReceiptAmount - p);
                            rt.PenalReceivedAmount = R(rt.PenalReceivedAmount - pi);
                            if (rt.InstalmentAmount > 0) rt.NoOfInstalments = (int)Math.Round(rt.DepositReceiptAmount / rt.InstalmentAmount);
                            var rl = lines.FirstOrDefault(l => l.Demand_Type == "R" && l.TD_Id == rt.TD_Id);
                            if (rl != null)
                            {
                                rl.RD_Receipt = R(Math.Max(0, rl.RD_Receipt - p));
                                rl.RD_PI_Receipt = R(Math.Max(0, rl.RD_PI_Receipt - pi));
                                EcsDemandAppropriator.Total(rl);
                            }
                            break;
                    }
                    total = R(total + p + i + pi);
                }

                // ----- the voucher: receipts move to the excess ledger, the debit side is unchanged -----
                var vocLines = rc.Receipts.VoucherTrns;
                foreach (var (ledId, amount) in debitOff)
                {
                    double left = amount;
                    foreach (var v in vocLines.Where(v => v.Led_Id == ledId && v.Voc_Rpt > 0))
                    {
                        double take = Math.Min(left, v.Voc_Rpt);
                        v.Voc_Rpt = R(v.Voc_Rpt - take);
                        left = R(left - take);
                        if (left <= 0) break;
                    }
                    if (left > Tolerance) reasons.Add($"The voucher has no receipt of {amount:N2} on ledger {ledId}.");
                }
                if (reasons.Count > 0) { _unitOfWork.RollBack(); return Fail("The refund cannot be saved.", reasons.Distinct().ToList()); }

                var alloc = await _unitOfWork.EcsRecovery.CreateIdAllocatorAsync(brCode);
                var zero = alloc.ZeroId;
                await alloc.PrimeSerialsAsync(Array.Empty<decimal>(), new[] { rc.Member.MemId }, Array.Empty<decimal>());
                var posting = new EcsRecoverySavePosting();
                var excessLine = vocLines.FirstOrDefault(v => v.Led_Id == rc.ExcessLedId && v.Voc_Pmt == 0);
                if (excessLine != null) excessLine.Voc_Rpt = R(excessLine.Voc_Rpt + total);
                else
                {
                    var tmpl = vocLines.First();
                    posting.VoucherTrns.Add(new Fin_Voucher_Trn
                    {
                        Voc_Trn_Id = alloc.NextVocTrnId(),
                        Voc_Id = rc.VocId,
                        Led_Id = rc.ExcessLedId,
                        Voc_Rpt = total,
                        Voc_Pmt = 0,
                        Voc_Trn_Type = VocTrnTypeAdjustment,
                        Voc_Narr = tmpl.Voc_Narr,
                        Voc_Cash_Adj_Id = 0,
                        FinVocTr_Delete = false,
                        Status = "",
                        Description = "",
                        Mem_Id = zero,
                        Loan_Id = zero,
                        Usr_Id = ctx.UsrId,
                        Yr_Id = ctx.YrId,
                        BrCode = brCode,
                        Voc_Status = "V"
                    });
                }

                var due = rc.Master.DemandDate!.Value.Date;
                posting.MemTrns.Add(MemTrn(2, rc.Member.MemId, rc.ExcessLedId, due, total, rc.VocId, zero, alloc, ctx));

                int recoveryId = lines.Where(l => l.Recovery_Id > 0).Select(l => l.Recovery_Id).DefaultIfEmpty(0).Max();
                var b = NewLine("B", rc.Member.MemId, request.DemandId, recoveryId, DateOnly.FromDateTime(ctx.CurrentDate.Date), zero, alloc, ctx);
                b.Ecs41_Version=rc.Master.Ecs41_Version;
                b.Creditor_Led_Id = rc.ExcessLedId;
                b.Creditor_Collection = total;
                b.Voc_Id = rc.VocId;
                b.Is_Recovery_Saved = true;
                EcsDemandAppropriator.Total(b);

                await _unitOfWork.EcsRecovery.AddLinesAsync(new[] { b });
                await _unitOfWork.EcsRecovery.AddSaveAsync(posting);
                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
                return new EcsRecoveryResultVM
                {
                    Success = true,
                    VocNo = rc.Receipts.Vouchers.FirstOrDefault()?.Voc_No,
                    Message = $"{total:N2} of member {rc.Member.MemberNo}'s recovery moved to the excess recovery ledger (voucher {rc.Receipts.Vouchers.FirstOrDefault()?.Voc_No})."
                };
            }
            catch (Exception ex)
            {
                _unitOfWork.RollBack();
                throw Wrap(ex, "Nothing was refunded.");
            }
        }

        // Pre-spec-34 vouchers grouped both RD heads under the scheme deposit ledger. With no per-receipt
        // snapshot, reconcile the complete legacy distribution before touching any member's share.
        private async Task<Dictionary<(string, decimal), (decimal, decimal, decimal)>?> GetLegacyRefundLedgersAsync(decimal vocId, string brCode)
        {
            var all = await _unitOfWork.EcsRecovery.GetReceiptsForUpdateAsync(vocId, brCode);
            var loans = await _unitOfWork.EcsRecovery.GetLoansAsync(all.LoanTrns.Select(t => t.Loan_Id), brCode);
            var schemes = await _unitOfWork.EcsRecovery.GetSchemesAsync(loans.Values.Select(l => l.SchemeId), brCode);
            var deposits = await _unitOfWork.EcsRecovery.GetDepositLedgersAsync(brCode);
            var rds = await _unitOfWork.EcsRdReceipt.GetRdLedgersAsync(all.RdTrns.Select(t => t.TD_Id), brCode);

            var result = new Dictionary<(string, decimal), (decimal, decimal, decimal)>();
            var expected = new Dictionary<decimal, double>();
            void Add(decimal ledger, double amount)
            {
                if (amount != 0) expected[ledger] = R(expected.GetValueOrDefault(ledger) + amount);
            }
            foreach (var t in all.LoanTrns)
            {
                if (!loans.TryGetValue(t.Loan_Id, out var loan) || !schemes.TryGetValue(loan.SchemeId, out var scheme)) return null;
                result[("L", t.Trn_Id)] = (scheme.PrlLed_Id, scheme.IntLed_Id, scheme.PILed_Id);
                Add(scheme.PrlLed_Id, t.PrlColl_Amt);
                Add(scheme.IntLed_Id, t.IntColl_Amt);
                Add(scheme.PILed_Id, t.PIColl_Amt);
            }
            foreach (var t in all.DepositTrns)
            {
                var d = deposits.GetValueOrDefault(t.Deposit_Id);
                result[("D", t.Trn_Id)] = (d.LedId, 0, d.PiLedId);
                Add(d.LedId, t.Receipt_Amount);
                Add(d.PiLedId, t.Penal_Interest_Received_Amount);
            }
            foreach (var t in all.RdTrns)
            {
                var ledger = rds.GetValueOrDefault(t.TD_Id).LedId;
                result[("R", t.TDTrn_Id)] = (ledger, 0, ledger);
                Add(ledger, t.DepositReceiptAmount + t.PenalReceivedAmount);
            }
            foreach (var t in all.MemTrns) Add(t.Led_Id, t.Rpt_Amt);
            var actual = all.VoucherTrns.Where(t => t.Voc_Rpt != 0).GroupBy(t => t.Led_Id)
                .ToDictionary(g => g.Key, g => R(g.Sum(t => t.Voc_Rpt)));
            return expected.Count == actual.Count && expected.All(kv => actual.GetValueOrDefault(kv.Key) == kv.Value) ? result : null;
        }

        /// <summary>Takes a refund off the current collection first, then the arrear (the reverse of the split).</summary>
        private static (double current, double arrear) Unwind(double current, double arrear, double refund)
        {
            double fromCurrent = Math.Min(Math.Max(0, current), refund);
            double fromArrear = Math.Min(Math.Max(0, arrear), refund - fromCurrent);
            return (R(current - fromCurrent), R(arrear - fromArrear));
        }

        // =====================================================================
        // Revised demand inputs
        // =====================================================================

        /// <summary>A loan line's fresh accrual to its receipt date (spec 13a §4.2), stamped on the R row at save (§5.1).</summary>
        private sealed record FreshAccrual(DateTime ReceiptDate, double Interest, DateTime IntCalcDate, double Penal, DateTime? PICalcDate);

        private sealed class RevisionInputs
        {
            public bool Daily { get; set; }
            public Dictionary<decimal,ReceiptPlan> Receipts { get; } = [];
            public List<Ecs41ProjectionResult> Results { get; } = [];
            public DateTime DueDate { get; set; }
            public Dictionary<decimal, EcsRecoveryLoanRow> Loans { get; set; } = new();
            public Dictionary<decimal, EcsAppropriationLoan> AppropriationLoans { get; set; } = new();
            public List<EcsRecoveryLoanRow> OpenLoans { get; set; } = new();
            public Dictionary<(decimal, decimal), double> DueTo { get; set; } = new();
            /// <summary>Per L loan: interest / penal booked by this demand's own D row(s).</summary>
            public Dictionary<decimal, (double Int, double PI)> DemandCalc { get; set; } = new();
            public Dictionary<decimal, FreshAccrual> Fresh { get; set; } = new();
            public Dictionary<(decimal MemId, int DepositId), EcsRecoveryDepositRow> Deposits { get; set; } = new();
            public Dictionary<decimal, EcsRecoveryRdRow> Rds { get; set; } = new();
            public Dictionary<decimal, EcsRecoveryMemberRow> Members { get; set; } = new();
        }

        /// <summary>
        /// Everything the revised demand as on the recovery date needs (spec 13a §4): loan ledgers with the fresh accrual
        /// to each loan's receipt date, deposit and RD sums, due-to balances. Ledger sums cover every valid row, all dates.
        /// </summary>
        private async Task<RevisionInputs> LoadRevisionInputsAsync(List<Mem_Demand> lines, IEnumerable<decimal> recoveringMembers,
            decimal demandId, DateTime dueDate, EcsUserContextVM ctx,bool daily)
        {
            var brCode=ctx.BrCode;
            var due = dueDate.Date;
            var loanIds = lines.Where(l => l.Demand_Type == "L").Select(l => l.Loan_Id).Distinct().ToList();
            var inputs = new RevisionInputs
            {
                DueDate = due,
                Loans = await _unitOfWork.EcsRecovery.GetLoansAsync(loanIds, brCode),
                OpenLoans = await _unitOfWork.EcsRecovery.GetOpenLoansOfMembersAsync(recoveringMembers, brCode),
                DueTo = daily ? new() : await _unitOfWork.EcsRecovery.GetDueToBalancesAsync(lines.Where(l => l.Demand_Type == "S").Select(l => l.Mem_Id), brCode),
                Deposits = await _unitOfWork.EcsRecovery.GetDepositRevisionAsync(lines.Where(l => l.Demand_Type == "D").Select(l => l.Mem_Id), due, brCode),
                Rds = await _unitOfWork.EcsRecovery.GetRdRevisionAsync(lines.Where(l => l.Demand_Type == "R").Select(l => l.TD_Id), due, brCode),
                Members = (await _unitOfWork.EcsRecovery.GetMembersByIdAsync(lines.Select(l => l.Mem_Id), brCode))
                    .GroupBy(m => m.MemId).ToDictionary(g => g.Key, g => g.First())
            };
            inputs.AppropriationLoans = inputs.Loans.ToDictionary(kv => kv.Key, kv => ToAppropriationLoan(kv.Value));

            if (daily)
            {
                await DailyInputsAsync(inputs,lines,demandId,ctx);
                return inputs;
            }
            var accrual = await _unitOfWork.EcsRecovery.GetAccrualInputsAsync(loanIds, brCode);
            foreach (var loanId in loanIds)
            {
                if (!accrual.TryGetValue(loanId, out var acc)) continue;
                var rows = acc.Trns;
                var mine = rows.Where(t => t.Demand_Id == demandId && t.Trn_Status == "D").ToList();
                inputs.DemandCalc[loanId] = (R(mine.Sum(t => t.IntCalc_Amt)), R(mine.Sum(t => t.PICalc_Amt)));

                // Receipt date (§5, decision Q3): the due date, or later when the loan was sanctioned or has a row after it.
                var sanDate = inputs.Loans.TryGetValue(loanId, out var ln) ? ln.SanDate?.Date : null;
                var receiptDate = ReceiptDate(due, sanDate, rows.Count > 0 ? rows.Max(t => t.Trn_Date) : null);

                DateTime? disbDate = rows.Where(t => t.Trn_Status == "I" && t.Disb_Date.HasValue).Min(t => t.Disb_Date)
                                     ?? rows.Where(t => t.Disb_Amt > 0).Select(t => (DateTime?)t.Trn_Date).Min();
                DateTime? lastInt = rows.Max(t => t.IntCalc_Date) ?? disbDate;
                DateTime? lastPi = rows.Max(t => t.PICalc_Date) ?? disbDate;
                var deltas = rows.Select(t => new EcsTrnDelta(t.Trn_Date, t.Disb_Amt, t.Prl_Dem, t.PrlColl_Amt, t.IntCalc_Amt, t.IntColl_Amt)).ToList();
                var rates = acc.Rates.Select(r => new EcsRateEvent(r.Roi_Wef, r.Roi, r.Pi)).ToList();

                // An expired member's interest stops at the expiry date, as in the demand (spec 12).
                var member = ln != null ? inputs.Members.GetValueOrDefault(ln.MemId) : null;
                var stop = EcsDemandCalculator.InterestStopDate(member?.IsExpired ?? false, member?.ExpiredDate);
                var appDate = stop.HasValue && stop.Value < receiptDate ? stop.Value : receiptDate;

                double freshInt = lastInt.HasValue
                    ? EcsInterestCalculator.Calculate(EcsAccrualHead.Interest, acc.IntApplication, deltas, rates, acc.Roi, acc.Pi, lastInt.Value, appDate).Amount
                    : 0;
                bool penal = EcsInterestCalculator.PenalApplies(acc.PIApplication);
                double freshPi = penal && lastPi.HasValue
                    ? EcsInterestCalculator.Calculate(EcsAccrualHead.Penal, acc.PIApplication, deltas, rates, acc.Roi, acc.Pi, lastPi.Value, appDate).Amount
                    : 0;
                inputs.Fresh[loanId] = new FreshAccrual(
                    receiptDate,
                    freshInt,
                    Max(receiptDate, lastInt),
                    freshPi,
                    penal ? Max(receiptDate, lastPi) : null);
            }
            return inputs;
        }

        /// <summary>A loan receipt's date: the due date, never before the sanction or the loan's last transaction.</summary>
        private static DateTime ReceiptDate(DateTime due, DateTime? sanDate, DateTime? lastTrn) =>
            new[] { due.Date, sanDate?.Date ?? due.Date, lastTrn?.Date ?? due.Date }.Max();

        private static DateTime Max(DateTime a, DateTime? b) => b.HasValue && b.Value.Date > a.Date ? b.Value.Date : a.Date;

        private static void ReviseLine(Mem_Demand l, RevisionInputs inputs)
        {
            if (inputs.Daily && l.Demand_Type=="L")
            {
                var loan=inputs.Loans.GetValueOrDefault(l.Loan_Id);
                EcsRecoveryInterest.ReviseLoan(l,loan==null ? 0 : (decimal)loan.Disb-(decimal)loan.PrlColl,
                    DateOnly.FromDateTime(inputs.DueDate),inputs.Receipts.GetValueOrDefault(l.Loan_Id)?.Portions??[]);
                return;
            }
            var input = new EcsLineRevision();
            switch (l.Demand_Type)
            {
                case "L":
                    if (inputs.Loans.TryGetValue(l.Loan_Id, out var ln))
                    {
                        var calc = inputs.DemandCalc.GetValueOrDefault(l.Loan_Id);
                        var fresh = inputs.Fresh.GetValueOrDefault(l.Loan_Id);
                        input = input with
                        {
                            Loan = new EcsLoanRevision(new EcsLoanBalance(ln.Disb, ln.PrlColl, ln.IntCalc, ln.IntColl, ln.PICalc, ln.PIColl),
                                calc.Int, calc.PI, fresh?.Interest ?? 0, fresh?.Penal ?? 0)
                        };
                    }
                    break;
                case "D":
                    bool memberClosed = !(inputs.Members.GetValueOrDefault(l.Mem_Id)?.IsOpen ?? false);
                    var d = inputs.Deposits.GetValueOrDefault((l.Mem_Id, l.Deposit_Id));
                    // Closed: the member has left, or a payment since the due date took the deposit to nil.
                    bool closed = memberClosed || (d != null && d.SincePaid > 0 && d.AllReceipt - d.AllPaid <= Tolerance);
                    input = input with
                    {
                        Deposit = d == null
                            ? new EcsDepositRevision(0, 0, 0, 0, 0, 0, closed)
                            : new EcsDepositRevision(d.BeforeDemand, d.BeforeReceipt, d.BeforePiCalc, d.BeforePiReceived,
                                d.SinceReceipt, d.SincePiReceived, closed)
                    };
                    // No ledger row at all: keep the demanded figures (e.g. the first demand of a new member).
                    if (d == null && !closed) input = input with { Deposit = null };
                    break;
                case "R":
                    if (inputs.Rds.TryGetValue(l.TD_Id, out var rd))
                    {
                        bool rdClosed = rd.Closed || rd.Paid > 0;
                        var figures = rdClosed ? null : EcsDemandCalculator.Rd(
                            new EcsDemandRd(rd.TdId, rd.ValueDate, rd.PeriodInMonths, rd.Instalment, rd.Received,
                                rd.PenalCalcBeforeDue, rd.PenalReceived, rd.PenalRate), inputs.DueDate);
                        input = input with { Rd = new EcsRdRevision(figures, rdClosed) };
                    }
                    break;
                case "S":
                    input = input with { DueTo = inputs.DueTo.GetValueOrDefault((l.Mem_Id, l.Debtor_Led_Id)) };
                    break;
            }
            EcsDemandAppropriator.Revise(l, input);
        }

        private static EcsAppropriationLoan ToAppropriationLoan(EcsRecoveryLoanRow l) =>
            new(l.LoanId, l.SchemeId, l.SanDate, Math.Max(0, R(l.Disb - l.PrlColl)));

        // =====================================================================
        // Guards / loading
        // =====================================================================

        private async Task<(Mem_Demand_Master? master, Mem_Demand_Status? status, List<Mem_Demand_Status>? statuses, string? error)>
            LoadOfficeAsync(decimal demandId, decimal officeId, string brCode)
        {
            var master = await _unitOfWork.EcsDemand.GetMasterForUpdateAsync(demandId, brCode);
            if (master?.DemandDate == null) return (null, null, null, "The demand no longer exists.");
            if (!master.IsDemandUpdated || master.Voc_Status!="V" || master.Ecs41_Origin=="preliminary")
                return (null,null,null,"Recovery requires a verified, posted final demand.");
            if (await _unitOfWork.DailyLoanInterest.CutoverAsync(brCode)!=null && master.Ecs41_Origin!="final")
                return (null,null,null,"Reconcile legacy demand before recovery.");
            var statuses = await _unitOfWork.EcsDemand.GetStatusRowsForUpdateAsync(demandId, brCode);
            var matches = statuses.Where(s => s.Office_Id == officeId).ToList();
            if (master.Ecs41_Origin=="final" && (matches.Count!=1 || matches[0].Ecs41_Version!=master.Ecs41_Version))
                return (null,null,null,"The selected pay office does not match this final demand.");
            var stats = await _unitOfWork.EcsRecovery.GetMemberStatsAsync(demandId, brCode, officeId);
            var office = await BuildOfficeAsync(demandId, officeId, brCode, matches, stats);
            if (office.Conflict != null) return (null, null, null, office.Conflict);
            return (master, matches.Single(), statuses, null);
        }

        private async Task<string?> CommonGuardsAsync(EcsUserContextVM ctx)
        {
            if (!await IsEcsAsync(ctx.BrCode)) return "Recovery Appropriation is available only to ECS societies.";
            return await CheckBusinessDayAsync(ctx);
        }

        private async Task<string?> CheckBusinessDayAsync(EcsUserContextVM ctx)
        {
            var daily=await _unitOfWork.DepositInterest.CutoverAsync(ctx.BrCode,DateOnly.FromDateTime(ctx.CurrentDate))!=null;
            var day=daily ? await _unitOfWork.MemberDepositPayment.GetBusinessDayAsync(ctx.BrCode) : null;
            var open=daily ? day?.Calendar_Date : await _unitOfWork.EcsDemand.GetOpenBusinessDayAsync(ctx.BrCode);
            if (day!=null && (day.Yr_Id<=0 || day.Yr_Id!=ctx.YrId)) return "Check the settlement financial year and log in again.";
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

        // =====================================================================
        // Mapping
        // =====================================================================

        private static bool IsDemandLine(Mem_Demand l) => l.Demand_Type is "L" or "D" or "S" or "R";

        private static bool HasSaveRole(EcsUserContextVM ctx) =>
            ctx.Roles.Any(role => role is RoleConstants.Checker or RoleConstants.Admin);

        /// <summary>Spec 13a §6: the caller appropriated this office and is not Admin, so may not check it.</summary>
        private static bool IsOwn(Mem_Demand_Status s, EcsUserContextVM ctx) =>
            s.Is_Appropriated && s.Appropriated_By == ctx.UsrId && !ctx.IsAdmin;

        private Task<Dictionary<decimal, string>> UserNamesAsync(IEnumerable<Mem_Demand_Status> statuses, string brCode) =>
            _unitOfWork.EcsRecovery.GetUserNamesAsync(
                statuses.SelectMany(s => new[] { s.Appropriated_By, s.Rejected_By }).Where(x => x.HasValue).Select(x => x!.Value), brCode);

        private async Task<EcsRecoveryOfficeVM> BuildOfficeAsync(decimal demandId, decimal officeId, string brCode,
            List<Mem_Demand_Status> statuses, List<EcsRecoveryMemberStat> stats)
        {
            var names = await _unitOfWork.EcsRecovery.GetOfficeNamesAsync(brCode);
            var vouchers = await _unitOfWork.EcsRecovery.GetVoucherNosAsync(statuses.Select(s => s.Voc_Id), brCode);
            var users = await UserNamesAsync(statuses, brCode);
            return BuildOffice(demandId, officeId, brCode, statuses, stats, names, vouchers, users);
        }

        private static EcsRecoveryOfficeVM BuildOffice(decimal demandId, decimal officeId, string brCode,
            List<Mem_Demand_Status> statuses, IEnumerable<EcsRecoveryMemberStat> stats, Dictionary<decimal, string> names,
            Dictionary<decimal, (string? Combined, string? Receipt, string? Payment)> vouchers, Dictionary<decimal, string> users)
        {
            var office = new EcsRecoveryOfficeVM
            {
                OfficeId = officeId, OfficeName = names.GetValueOrDefault(officeId) ?? $"Office {officeId}",
                Members = stats.Count(s => s.HasDemand), Demand = R(stats.Sum(s => s.Demand)), Recovery = R(stats.Sum(s => s.Recovery))
            };
            EcsRecoveryOfficeVM Conflict(string reason)
            {
                office.Conflict = $"Branch {brCode}, demand {demandId}, office {officeId}: {reason}. Reconcile these records before processing recovery.";
                return office;
            }

            if (statuses.Count != 1) return Conflict($"{statuses.Count} active recovery status rows");
            if (!names.ContainsKey(officeId)) return Conflict("missing or ambiguous pay office mapping");

            var s = statuses.Single();
            bool hasVoucher = s.Voc_Id != 0 && s.Voc_Id != BranchScopedId.Floor(brCode);
            if ((hasVoucher && (!s.Is_Recovery_Saved || !vouchers.ContainsKey(s.Voc_Id)))
                || (s.Is_Recovery_Saved && office.Recovery > Tolerance && !hasVoucher)
                || stats.Any(x => x.MinVoucher.HasValue && (x.MinVoucher != s.Voc_Id || x.MaxVoucher != s.Voc_Id)))
                return Conflict("conflicting or missing recovery voucher");

            office.IsSaved = s.Is_Recovery_Saved;
            office.IsAppropriated = s.Is_Appropriated;
            office.VocId = s.Voc_Id;
            (office.VocNo, office.ReceiptNo, office.PaymentNo) = vouchers.GetValueOrDefault(s.Voc_Id);
            office.RecoveryId = s.Is_Appropriated ? stats.Select(x => x.RecoveryId).DefaultIfEmpty().Max() : 0;
            office.RecoveryDate = s.Is_Appropriated ? stats.Max(x => x.RecoveryDate)?.ToDateTime(TimeOnly.MinValue) : null;
            office.AppropriatedBy = s.Is_Appropriated ? s.Appropriated_By : null;
            office.AppropriatedByName = office.AppropriatedBy is { } by ? users.GetValueOrDefault(by) ?? $"User {by}" : null;
            office.AppropriatedOn = s.Is_Appropriated ? s.Appropriated_On : null;
            office.RejectReason = s.Is_Appropriated ? null : s.Reject_Reason;
            office.RejectedByName = !s.Is_Appropriated && s.Rejected_By is { } rb ? users.GetValueOrDefault(rb) ?? $"User {rb}" : null;
            office.RejectedOn = s.Is_Appropriated ? null : s.Rejected_On;
            return office;
        }

        private static EcsRecoveryLineVM ToLineVM(Mem_Demand l, Dictionary<string, string> labels, bool revised)
        {
            string key = l.Demand_Type switch
            {
                "L" or "A" => $"L:{l.Loan_Id}",
                "D" => $"D:{l.Deposit_Id}",
                "R" => $"R:{l.TD_Id}",
                "S" => $"S:{l.Debtor_Led_Id}",
                _ => ""
            };
            string account = l.Demand_Type == "B" ? "Excess recovery" : labels.GetValueOrDefault(key) ?? l.Demand_Type ?? "";
            if (l.Demand_Type == "A") account += " (advance)";
            return new EcsRecoveryLineVM
            {
                Type = l.Demand_Type,
                Account = account,
                Stopped = l.Stop_Demand,
                Demand = IsDemandLine(l) && !l.Stop_Demand ? R(revised ? l.Total_Demand2 : l.Total_Demand) : 0,
                Principal = R(l.Loan_Prl_Arrear_Collection + l.Loan_Prl_Current_Collection),
                Interest = R(l.Loan_Int_Arrear_Collection + l.Loan_Int_Current_Collection),
                Penal = R(l.loan_PI_Arrear_Collection + l.Loan_PI_Current_Collection + l.Deposit_Arrear_PI_Collection + l.Deposit_Current_PI_Collection),
                Amount = R(l.Deposit_Arrear_Collection + l.Deposit_Current_Collection + l.Debtor_Total_Collection + l.RD_Total_Receipt + l.Creditor_Collection),
                Collected = R(l.Total_Collection)
            };
        }

        private static EcsRecoveryHeadTotalsVM HeadTotals(List<Mem_Demand> lines)
        {
            var live = lines.Where(l => !l.Stop_Demand).ToList();
            var loans = live.Where(l => l.Demand_Type == "L").ToList();
            return new EcsRecoveryHeadTotalsVM
            {
                Principal = R(loans.Sum(l => l.Loan_Prl_Arrear_Collection + l.Loan_Prl_Current_Collection)),
                Interest = R(loans.Sum(l => l.Loan_Int_Arrear_Collection + l.Loan_Int_Current_Collection)),
                Penal = R(loans.Sum(l => l.loan_PI_Arrear_Collection + l.Loan_PI_Current_Collection)
                          + live.Sum(l => l.Deposit_Arrear_PI_Collection + l.Deposit_Current_PI_Collection)),
                Deposit = R(live.Sum(l => l.Deposit_Arrear_Collection + l.Deposit_Current_Collection)),
                DueTo = R(live.Sum(l => l.Debtor_Total_Collection)),
                Rd = R(live.Sum(l => l.RD_Total_Receipt)),
                Advance = R(live.Where(l => l.Demand_Type == "A").Sum(l => l.Loan_Total_Collection)),
                Excess = R(live.Sum(l => l.Creditor_Collection)),
                Total = R(live.Sum(l => l.Total_Collection))
            };
        }

        private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max];
        private static double R(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        private static EcsRecoveryResultVM Fail(string message, List<string>? reasons = null) =>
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
