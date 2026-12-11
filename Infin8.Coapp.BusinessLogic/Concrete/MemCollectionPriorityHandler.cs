using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic;

public class MemCollectionPriorityHandler : IMemCollectionPriorityHandler
{
    readonly IUnitOfWork _unitOfWork;
    public MemCollectionPriorityHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<CollectionPriorityStateVM> GetStateAsync(string brCode)
    {
        var existing = await _unitOfWork.MemCollectionPriority.GetMemCollectionPriorityAsync(brCode);
        var options = await _unitOfWork.MemCollectionPriority.GetOptionsAsync(brCode);
        var ledgers = options.SelectMany(o => o.Rows).GroupBy(r => r.LedgerId)
            .ToDictionary(g => g.Key, g => g.First().LedgerName);
        return new()
        {
            Version = Version(existing), Options = options,
            Priorities = existing.Select(p => new CollectionPriorityRowVM
            {
                Id = p.Priority_Id, Number = p.PriorityNo ?? 0, Name = p.PriorityName ?? "",
                Type = p.PriorityType ?? "", SchemeId = p.Scheme_Id ?? 0, DepositId = p.Deposit_Id ?? 0,
                LedgerId = p.PriorityLed_Id ?? 0, LedgerName = ledgers.GetValueOrDefault(p.PriorityLed_Id ?? 0, "")
            }).ToList()
        };
    }

    public async Task AddAsync(AddCollectionPriorityVM request, string brCode, decimal userId)
    {
        Validator.ValidateObject(request, new ValidationContext(request), true);
        _unitOfWork.BeginTransaction();
        try
        {
            await _unitOfWork.MemCollectionPriority.LockAsync(brCode);
            var existing = await _unitOfWork.MemCollectionPriority.GetMemCollectionPriorityAsync(brCode);
            if (request.Version != Version(existing))
                throw new ValidationException("The priorities changed. Refresh the list and try again.");
            var options = await _unitOfWork.MemCollectionPriority.GetOptionsAsync(brCode);
            var option = options.SingleOrDefault(o => o.Key == request.OptionKey)
                ?? throw new ValidationException("Select an available priority from this branch.");
            var rows = option.Rows;
            var zero = BranchScopedId.Floor(brCode);
            foreach (var row in rows)
            {
                bool duplicate = existing.Any(p =>
                    row.SchemeId > 0 ? p.Scheme_Id == row.SchemeId :
                    row.DepositId > 0 ? p.Deposit_Id == row.DepositId :
                    row.Type == "DTO" ? p.PriorityType == "DTO" &&
                        (row.LedgerId == zero || p.PriorityLed_Id == zero || p.PriorityLed_Id == 0 || p.PriorityLed_Id == row.LedgerId) :
                    p.PriorityType == row.Type || p.PriorityLed_Id == row.LedgerId && row.LedgerId != zero);
                if (duplicate) throw new ValidationException("This scheme, deposit or collection head already has an active priority.");
            }
            int last = existing.Select(p => p.PriorityNo ?? 0).DefaultIfEmpty().Max();
            if (request.Position > (long)last + 1)
                throw new ValidationException($"Priority number must be between 1 and {(long)last + 1}.");
            int? excessPosition = existing.Where(p => p.PriorityType == "DBY").Select(p => p.PriorityNo).Min();
            if (excessPosition.HasValue && request.Position > excessPosition)
                throw new ValidationException("Insert the new priority before excess recovery (DBY), which takes all remaining money.");
            if (rows.Any(r => r.Type == "DBY") && request.Position != (long)last + 1)
                throw new ValidationException("Excess recovery (DBY) must be added at the end.");
            await _unitOfWork.MemCollectionPriority.InsertAsync(existing, rows, request.Position, brCode, userId);
            await _unitOfWork.CompleteAsync();
            _unitOfWork.CommitTransaction();
        }
        catch
        {
            _unitOfWork.RollBack();
            throw;
        }
    }

    private static string Version(IEnumerable<Mem_CollectionPriority> rows) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(string.Join(";", rows.Select(p =>
            $"{p.Priority_Id}:{p.PriorityNo}:{p.PriorityType}:{p.Scheme_Id}:{p.Deposit_Id}:{p.PriorityLed_Id}:{p.PriorityName}")))));
}
