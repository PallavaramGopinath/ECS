using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class MapSuspenseAccountsHandler : IMapSuspenseAccountsHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public MapSuspenseAccountsHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<bool> AddMapSuspenseAccountsAsync(Map_SuspenseAccounts mapSuspensAccounts)
        {
            bool result = false;
            try
            {
                result = await _unitOfWork.MapSuspenseAccounts.AddMapSuspenseAccountsAsync(mapSuspensAccounts);
                await _unitOfWork.CompleteAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Mapping Suspense accounts not saved");
            }
            return result;
        }

        public async Task<bool> EditMapSuspenseAccountsAsync(Map_SuspenseAccounts mapSuspensAccounts)
        {
            bool result = false;
            try
            {
                result = await _unitOfWork.MapSuspenseAccounts.EditMapSuspenseAccountsAsync(mapSuspensAccounts);
                await _unitOfWork.CompleteAsync();
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Mapping Suspense accounts not deleted");
            }
            return result;
        }

        public async Task<List<DropdownItem>> GetSuspenseLedgerItemsBySupenseTypeAsync(int suspenseType, string brCode)
        {
            return await _unitOfWork.MapSuspenseAccounts.GetSuspenseLedgerItemsBySupenseTypeAsync(suspenseType, brCode);
        }

        public async Task<List<Map_SuspenseAccounts>> GetSuspenseLedgerAsync(string brCode)
        {
            return await _unitOfWork.MapSuspenseAccounts.GetSuspenseLedgerAsync(brCode);
        }

        public async Task UpdateMapSuspenseAccountsAsync(string brCode, List<SuspenseMappingChange> changes)
        {
            var existing = (await GetSuspenseLedgerAsync(brCode)).ToDictionary(x => x.Led_Id);
            var removed = new Dictionary<decimal, Map_SuspenseAccounts>();
            foreach (var change in changes)
            {
                if (change == null || change.SuspenseType is not (1 or 2 or 5 or 6) ||
                    (change.OriginalLedgerId == null && change.LedgerId == null))
                    throw new ArgumentException("Invalid suspense mapping.");

                if (change.OriginalLedgerId is decimal id &&
                    (!existing.TryGetValue(id, out var row) || row.Sus_Type != change.SuspenseType || !removed.TryAdd(id, row)))
                    throw new ArgumentException("The mapping has changed. Reload the page and try again.");
            }

            var ledgers = (await _unitOfWork.FinLedger.GetLedgerVMListAsync(brCode)).ToDictionary(x => x.Led_Id);
            var added = new Dictionary<decimal, Map_SuspenseAccounts>();
            foreach (var change in changes)
            {
                if (change.LedgerId is not decimal id) continue;
                var category = change.SuspenseType is 1 or 5 ? 1 : 2;
                if (!ledgers.TryGetValue(id, out var ledger) || ledger.Fnl_Id != category)
                    throw new ArgumentException("Select an active branch ledger for this suspense type.");
                if (added.ContainsKey(id) || (existing.ContainsKey(id) && !removed.ContainsKey(id)))
                    throw new ArgumentException($"Ledger {ledger.Led_Name} is already mapped.");

                // Keep interest settings when replacing a row or restoring a deleted ledger.
                var original = change.OriginalLedgerId is decimal oldId ? removed[oldId] : null;
                if (original == null && changes.Any(x => x.OriginalLedgerId == id && x.LedgerId == null))
                    original = removed[id];
                added[id] = new Map_SuspenseAccounts
                {
                    BrCode = brCode, Led_Id = id, Led_Name = ledger.Led_Name, Sus_Type = change.SuspenseType,
                    IntCalc_Application = original?.IntCalc_Application ?? 0,
                    IntLed_Id = original?.IntLed_Id ?? 0
                };
            }

            _unitOfWork.MapSuspenseAccounts.ApplyMappingChanges(removed, added);
            await _unitOfWork.CompleteAsync();
        }

        public async Task<List<Map_SuspenseAccounts>> GetLedgerOnWhichInterestCalculate(string brCode)
        {
            return await _unitOfWork.MapSuspenseAccounts.GetLedgerOnWhichInterestCalculate(brCode );
        }
    }
}
