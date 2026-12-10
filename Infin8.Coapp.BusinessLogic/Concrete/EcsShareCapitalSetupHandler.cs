using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;

namespace Infin8.Coapp.BusinessLogic;

public class EcsShareCapitalSetupHandler : IEcsShareCapitalSetupHandler
{
    readonly IUnitOfWork _unitOfWork;
    public EcsShareCapitalSetupHandler(IUnitOfWork unitOfWork) { _unitOfWork = unitOfWork; }

    public Task<bool> IsEcsAsync(string brCode) => _unitOfWork.EcsShareCapitalSetup.IsEcsAsync(brCode);
    public async Task<EcsShareCapitalSetupVM> GetAsync(string brCode) => (await LoadAsync(brCode)).View;

    private async Task<(EcsShareCapitalSetupVM View, Ecs_ShareCapital_Setup? Header,
        List<Ecs_ShareCapital_Loan_Schemes> Rows)> LoadAsync(string brCode)
    {
        var repo = _unitOfWork.EcsShareCapitalSetup;
        var header = await repo.GetSetupAsync(brCode);
        var rows = await repo.GetSelectionsAsync(brCode);
        var catalog = await repo.GetSchemeCatalogAsync(brCode);
        var mappings = await repo.GetMappingsAsync(brCode);
        var map = mappings.Count == 1 ? mappings[0] : null;
        var view = new EcsShareCapitalSetupVM
        {
            BrCode = brCode, SocietyName = await repo.GetSocietyNameAsync(brCode),
            IsConfigured = header != null && !header.SCSetup_Delete,
            Revision = header?.Revision ?? 0,
            LastSavedDate = header?.Selection_Date,
            BusinessDate = await repo.GetBusinessDateAsync(brCode),
            Percentage = map?.ShareCapitalPercentageOnLoanOS ?? 0,
            ShareCapitalLedgerId = map?.ShareCapital_Led_Id ?? 0
        };
        if (map == null)
            view.ValidationMessages.Add("Exactly one general mapping is required for this branch. Review General Mapping.");
        else
        {
            if (!double.IsFinite(view.Percentage) || view.Percentage < 0 || view.Percentage > 100)
            {
                view.ValidationMessages.Add("The mapped share-capital percentage must be between 0 and 100.");
                // Keep invalid database floating-point values out of the JSON response.
                if (!double.IsFinite(view.Percentage)) view.Percentage = 0;
            }
            view.ShareCapitalLedgerName = await repo.GetLedgerNameAsync(view.ShareCapitalLedgerId, brCode);
            if (view.ShareCapitalLedgerId <= 0 || view.ShareCapitalLedgerName == null)
                view.ValidationMessages.Add("Map an active share-capital ledger of this branch in General Mapping.");
        }
        if (view.BusinessDate == null)
            view.ValidationMessages.Add("Day Begin must be completed for this branch before saving setup.");

        var selected = rows.Where(r => !r.SCSelection_Delete && r.IsSelected).Select(r => r.Scheme_Id).ToHashSet();
        view.Schemes = catalog.Where(s => s.IsAvailable).ToList();
        foreach (var scheme in view.Schemes) scheme.IsSelected = selected.Contains(scheme.SchemeId);
        var available = view.Schemes.Select(s => s.SchemeId).ToHashSet();
        view.RemovedSelections = selected.Where(id => !available.Contains(id)).OrderBy(id => id)
            .Select(id => new EcsShareCapitalSchemeVM
            {
                SchemeId = id, SchemeName = catalog.FirstOrDefault(s => s.SchemeId == id)?.SchemeName ?? "Scheme no longer available",
                IsSelected = true, IsAvailable = false
            }).ToList();

        // Covers setup, catalogue, mapping and business-day changes, including identical-value saves.
        var snapshot = JsonSerializer.Serialize(new
        {
            brCode, Header = header, Rows = rows,
            Catalog = catalog,
            Mappings = mappings.OrderBy(m => m.ID).Select(m => new
            {
                m.ID, m.ShareCapital_Led_Id,
                Percentage = m.ShareCapitalPercentageOnLoanOS.ToString("R", CultureInfo.InvariantCulture)
            }),
            view.ShareCapitalLedgerName, view.BusinessDate
        });
        view.ViewToken = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot)));
        view.CanSave = view.ValidationMessages.Count == 0;
        return (view, header, rows);
    }

    public async Task<EcsShareCapitalSetupSaveResultVM> SaveAsync(EcsShareCapitalSetupSaveVM request, EcsUserContextVM context)
    {
        static EcsShareCapitalSetupSaveResultVM Fail(string message, bool conflict = false) =>
            new() { Message = message, IsConflict = conflict };

        if (string.IsNullOrWhiteSpace(context.BrCode) || context.UsrId <= 0 || context.YrId <= 0)
            return Fail("Session details are incomplete. Log in again.");
        if (request.SelectedSchemeIds == null || request.SelectedSchemeIds.Count != request.SelectedSchemeIds.Distinct().Count())
            return Fail("The selection contains duplicate or invalid scheme ids.");

        _unitOfWork.BeginTransaction();
        try
        {
            var repo = _unitOfWork.EcsShareCapitalSetup;
            await repo.LockForSaveAsync();
            if (!await repo.IsEcsAsync(context.BrCode))
            {
                _unitOfWork.RollBack();
                return Fail("Share-capital loan selection is available only for ECS societies.");
            }
            var (view, header, rows) = await LoadAsync(context.BrCode);
            if (!view.CanSave)
            {
                _unitOfWork.RollBack();
                return Fail(string.Join(" ", view.ValidationMessages));
            }
            if (view.ViewToken != request.ViewToken)
            {
                _unitOfWork.RollBack();
                return Fail("Setup, loan schemes, mapping or the business day changed. Reload and review the selection before saving.", true);
            }
            var date = view.BusinessDate!.Value.Date;
            if (date != context.CurrentDate.Date || date < context.YrBeginningDate.Date || date > context.YrEndDate.Date)
            {
                _unitOfWork.RollBack();
                return Fail("The open business day does not match this session and financial year. Log out and log in again.");
            }
            var activeIds = view.Schemes.Select(s => s.SchemeId).ToHashSet();
            if (request.SelectedSchemeIds.Any(id => !activeIds.Contains(id)))
            {
                _unitOfWork.RollBack();
                return Fail("Select only active type-1 loan schemes of this branch.");
            }
            var selected = request.SelectedSchemeIds.ToHashSet();
            var newRows = new List<Ecs_ShareCapital_Loan_Schemes>();
            foreach (var scheme in view.Schemes)
            {
                var row = rows.SingleOrDefault(r => r.Scheme_Id == scheme.SchemeId);
                if (row == null)
                {
                    row = new Ecs_ShareCapital_Loan_Schemes { BrCode = context.BrCode, Scheme_Id = scheme.SchemeId };
                    newRows.Add(row);
                }
                row.IsSelected = selected.Contains(scheme.SchemeId);
                row.SCSelection_Delete = false;
                row.Usr_Id = context.UsrId;
                row.Yr_Id = context.YrId;
                row.Selection_Date = date;
            }
            // Retain removed schemes for audit, but an explicit reviewed save retires their selection.
            foreach (var row in rows.Where(r => !activeIds.Contains(r.Scheme_Id)))
            {
                row.IsSelected = false;
                row.SCSelection_Delete = true;
                row.Usr_Id = context.UsrId;
                row.Yr_Id = context.YrId;
                row.Selection_Date = date;
            }
            if (header == null)
            {
                header = new Ecs_ShareCapital_Setup { BrCode = context.BrCode };
                await repo.AddSetupAsync(header);
            }
            header.Revision++;
            header.SCSetup_Delete = false;
            header.Usr_Id = context.UsrId;
            header.Yr_Id = context.YrId;
            header.Selection_Date = date;
            await repo.AddSelectionsAsync(newRows);
            await _unitOfWork.CompleteAsync();
            // Return a refreshed view from the same protected snapshot; no fallible reads after commit.
            var savedView = await GetAsync(context.BrCode);
            _unitOfWork.CommitTransaction();
            return new EcsShareCapitalSetupSaveResultVM
            {
                Success = true, Setup = savedView,
                Message = selected.Count == 0
                    ? "Setup saved. No loan purposes selected."
                    : $"Setup saved. {selected.Count} loan purpose(s) selected."
            };
        }
        catch
        {
            _unitOfWork.RollBack();
            throw;
        }
    }
}
