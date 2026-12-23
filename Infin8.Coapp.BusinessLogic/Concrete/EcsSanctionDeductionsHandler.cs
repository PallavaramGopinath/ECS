using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Npgsql;

namespace Infin8.Coapp.BusinessLogic;

public class EcsSanctionDeductionsHandler : IEcsSanctionDeductionsHandler
{
    public const string MissingTableMessage =
        "Sanction deductions are unavailable in this database. Apply 43-ecs-loan-sanction-modifications.sql and reload.";

    readonly IUnitOfWork _unitOfWork;
    public EcsSanctionDeductionsHandler(IUnitOfWork unitOfWork) { _unitOfWork = unitOfWork; }

    /// <summary>True when the failure is this table missing, not another script's.</summary>
    public static bool IsMissingTable(Exception ex) =>
        ex.GetBaseException() is PostgresException { SqlState: "42P01" } pg
        && pg.MessageText.Contains("loan_sanction_deductions", StringComparison.OrdinalIgnoreCase);

    public async Task<EcsSanctionDeductionSetupVM> GetSetupAsync(string brCode) => new()
    {
        Deductions = await _unitOfWork.EcsSanctionDeductions.GetDeductionsAsync(brCode, activeOnly: false),
        Ledgers = await _unitOfWork.EcsSanctionDeductions.GetSelectableLedgersAsync(brCode)
    };

    public Task<List<EcsSanctionDeductionVM>> GetActiveAsync(string brCode) =>
        _unitOfWork.EcsSanctionDeductions.GetDeductionsAsync(brCode, activeOnly: true);

    public async Task<EcsSanctionDeductionSaveResultVM> SaveAsync(EcsSanctionDeductionVM vm, EcsUserContextVM ctx)
    {
        static EcsSanctionDeductionSaveResultVM Fail(string message) => new() { Message = message };

        if (vm.DeductFrom is not (EcsSanctionDeductionVM.FromMember or EcsSanctionDeductionVM.FromSurety))
            return Fail("Choose Member or Surety member.");

        var repo = _unitOfWork.EcsSanctionDeductions;
        _unitOfWork.BeginTransaction();
        try
        {
            await repo.LockForSaveAsync();
            var error = await ApplyAsync(vm, ctx);
            if (error != null)
            {
                _unitOfWork.RollBack();
                return Fail(error);
            }
            await _unitOfWork.CompleteAsync();
            _unitOfWork.CommitTransaction();
            return new() { Success = true, Message = "Deduction saved." };
        }
        catch
        {
            _unitOfWork.RollBack();
            throw;
        }
    }

    private async Task<string?> ApplyAsync(EcsSanctionDeductionVM vm, EcsUserContextVM ctx)
    {
        var repo = _unitOfWork.EcsSanctionDeductions;
        var row = vm.Id > 0 ? await repo.GetByIdAsync(vm.Id, ctx.BrCode) : null;
        if (vm.Id > 0 && row == null) return "The deduction was not found. Reload the page.";

        // Switching a row off must work even when its ledger is no longer selectable.
        bool pairChanged = row == null || row.Ledger_Id != vm.LedgerId || row.Deduct_From != vm.DeductFrom;
        if ((pairChanged || vm.IsActive)
            && (await repo.GetSelectableLedgersAsync(ctx.BrCode)).All(l => l.Value != vm.LedgerId.ToString()))
            return "Select a ledger from the list.";

        var same = await repo.GetByLedgerAsync(vm.LedgerId, vm.DeductFrom, ctx.BrCode);
        if (same != null && same.Id != vm.Id)
            return same.Is_Active ? "This ledger is already in the list for the same member type."
                : "This ledger is already in the list but inactive. Make it active instead.";

        if (row == null)
        {
            row = new Loan_Sanction_Deductions { BrCode = ctx.BrCode };
            await repo.AddDeductionAsync(row);
        }
        row.Ledger_Id = vm.LedgerId;
        row.Deduct_From = vm.DeductFrom;
        row.Is_Active = vm.IsActive;
        row.Usr_Id = ctx.UsrId;
        row.Yr_Id = ctx.YrId;
        return null;
    }
}
