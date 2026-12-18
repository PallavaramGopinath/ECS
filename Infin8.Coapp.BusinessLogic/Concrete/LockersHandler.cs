using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public  class LockersHandler : ILockersHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public LockersHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        /// <summary>Vacant lockers for a new allotment, less those already named in a pending (I/M) allotment line.</summary>
        public async Task<List<LockerLookupDto>> GetAvailableLockerList(string brCode)
        {
            var lockers = await _unitOfWork.Lockers.GetAvailableLockerList(brCode);
            if (lockers.Count == 0) return lockers;
            var pending = await GetPendingLockerIdsAsync(brCode);
            return lockers.Where(l => !pending.Contains(l.Id)).ToList();
        }

        public async Task<bool> UpdateLockerStatusAsAllotted(decimal lockerId, string brCode)
        {
            return await _unitOfWork.Lockers.UpdateLockerStatusAsAllotted(lockerId, brCode);
        }

        #region Locker Master
        public async Task<LockerMasterDataDto> GetLockerMasterDataAsync(string brCode)
        {
            var lockers = await _unitOfWork.Lockers.GetLockerMasterListAsync(brCode);
            var pending = await GetPendingLockerIdsAsync(brCode);
            foreach (var locker in lockers)
                locker.IsPendingAllotment = pending.Contains(locker.Id);

            var sizes = await _unitOfWork.LockerSizeMaster.GetLockerSizesAsync(brCode);
            return new LockerMasterDataDto
            {
                Lockers = lockers
                    .OrderBy(x => decimal.TryParse(x.LockerNumber, out _) ? 0 : 1)
                    .ThenBy(x => decimal.TryParse(x.LockerNumber, out var number) ? number : 0)
                    .ThenBy(x => x.LockerNumber, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                Sizes = sizes.OrderBy(x => x.DisplayOrder).ThenBy(x => x.SizeName, StringComparer.OrdinalIgnoreCase).ToList(),
                Statuses = await _unitOfWork.LockerStatusMaster.GetLockerStatusesAsync()
            };
        }

        public async Task AddLockerAsync(LockerMasterDto dto, string brCode, decimal userId)
        {
            Validate(dto, brCode);
            if (dto.Id != 0) throw new ArgumentException("Invalid new locker.");
            if (dto.Status == LockerStatuses.Allotted)
                throw new ArgumentException("A locker is marked Allotted only by approving its allotment.");

            await InTransactionAsync(async () =>
            {
                await _unitOfWork.Lockers.LockLockersAsync();
                await CheckStatusAsync(dto.Status!);
                await CheckSizeAsync(dto.SizeId, brCode);
                await CheckNumberAsync(dto, brCode);
                await _unitOfWork.Lockers.AddLockerAsync(new Lockers
                {
                    Id = await _unitOfWork.Lockers.NextLockerIdAsync(brCode),
                    Locker_Number = dto.LockerNumber,
                    Size_Id = dto.SizeId,
                    Status = dto.Status,
                    BrCode = brCode,
                    Created_By = userId,
                    Created_At = DateTime.Now
                });
            });
        }

        public async Task EditLockerAsync(LockerMasterDto dto, string brCode)
        {
            Validate(dto, brCode);
            if (dto.Id <= 0) throw new ArgumentException("Select an existing locker.");

            await InTransactionAsync(async () =>
            {
                await _unitOfWork.Lockers.LockLockersAsync();
                var locker = await _unitOfWork.Lockers.GetLockerAsync(dto.Id, brCode)
                    ?? throw new KeyNotFoundException("Locker not found in this branch.");
                if (await _unitOfWork.Lockers.HasActiveAllotmentAsync(locker.Id, brCode))
                    throw new ArgumentException($"Locker {locker.Locker_Number} has an active allotment. It cannot be changed until the allotment is closed.");
                if ((await GetPendingLockerIdsAsync(brCode)).Contains(locker.Id))
                    throw new ArgumentException($"Locker {locker.Locker_Number} has an allotment waiting for approval. It cannot be changed now.");

                if (dto.Status != locker.Status)
                {
                    if (dto.Status == LockerStatuses.Allotted)
                        throw new ArgumentException("A locker is marked Allotted only by approving its allotment.");
                    await CheckStatusAsync(dto.Status!);
                }
                if (dto.SizeId != locker.Size_Id) await CheckSizeAsync(dto.SizeId, brCode);
                await CheckNumberAsync(dto, brCode);

                locker.Locker_Number = dto.LockerNumber;
                locker.Size_Id = dto.SizeId;
                locker.Status = dto.Status;
            });
        }

        public async Task DeleteLockerAsync(decimal lockerId, string brCode)
        {
            if (string.IsNullOrWhiteSpace(brCode)) throw new ArgumentException("Branch is required.");
            await InTransactionAsync(async () =>
            {
                await _unitOfWork.Lockers.LockLockersAsync();
                var locker = await _unitOfWork.Lockers.GetLockerAsync(lockerId, brCode)
                    ?? throw new KeyNotFoundException("Locker not found in this branch.");
                if (await _unitOfWork.Lockers.HasActiveAllotmentAsync(locker.Id, brCode))
                    throw new ArgumentException($"Locker {locker.Locker_Number} has an active allotment and cannot be deleted.");
                if (await _unitOfWork.Lockers.HasAnyAllotmentAsync(locker.Id, brCode))
                    throw new ArgumentException($"Locker {locker.Locker_Number} has been allotted before and cannot be deleted. Mark it Under Maintenance instead.");
                if ((await GetPendingLockerIdsAsync(brCode)).Contains(locker.Id))
                    throw new ArgumentException($"Locker {locker.Locker_Number} has an allotment waiting for approval and cannot be deleted.");
                _unitOfWork.Lockers.RemoveLocker(locker);
            });
        }

        static void Validate(LockerMasterDto dto, string brCode)
        {
            if (string.IsNullOrWhiteSpace(brCode)) throw new ArgumentException("Branch is required.");
            dto.LockerNumber = dto.LockerNumber?.Trim();
            dto.Status = dto.Status?.Trim();
            var errors = new List<ValidationResult>();
            if (!Validator.TryValidateObject(dto, new ValidationContext(dto), errors, true))
                throw new ArgumentException(string.Join(" ", errors.Select(x => x.ErrorMessage)));
        }

        async Task CheckStatusAsync(string status)
        {
            var statuses = await _unitOfWork.LockerStatusMaster.GetLockerStatusesAsync();
            if (!statuses.Any(x => x.Status_Code == status))
                throw new ArgumentException("Select a valid locker status.");
        }

        async Task CheckSizeAsync(decimal sizeId, string brCode)
        {
            var size = await _unitOfWork.LockerSizeMaster.GetLockerSizeAsync(sizeId, brCode)
                ?? throw new ArgumentException("Select a locker size of this branch.");
            if (!size.Is_Active)
                throw new ArgumentException($"Size {size.Size_Name} is inactive. Select an active size.");
        }

        async Task CheckNumberAsync(LockerMasterDto dto, string brCode)
        {
            if (await _unitOfWork.Lockers.LockerNumberExistsAsync(brCode, dto.LockerNumber!, dto.Id))
                throw new ArgumentException($"Locker number {dto.LockerNumber} already exists in this branch.");
        }

        /// <summary>Lockers named in a pending (I/M) allotment staging line; their JSON carries the LockerId.</summary>
        async Task<HashSet<decimal>> GetPendingLockerIdsAsync(string brCode)
        {
            var ids = new HashSet<decimal>();
            foreach (var json in await _unitOfWork.Lockers.GetPendingAllotmentDataAsync(brCode))
            {
                try
                {
                    var allotment = JsonbObject.ConvertFromJsonForLockerAllotment(json);
                    if (allotment != null && allotment.LockerId > 0) ids.Add(allotment.LockerId);
                }
                catch (JsonException ex)
                {
                    Console.WriteLine($"Locker master: unreadable pending allotment line skipped. {ex.Message}");
                }
            }
            return ids;
        }

        async Task InTransactionAsync(Func<Task> work)
        {
            _unitOfWork.BeginTransaction();
            try
            {
                await work();
                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
            }
            catch
            {
                _unitOfWork.RollBack();
                throw;
            }
        }
        #endregion
    }
}
