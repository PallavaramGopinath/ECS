using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public  class LockerSizeMasterHandler : ILockerSizeMasterHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public LockerSizeMasterHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task AddLockerSizeAsync(LockerSizeDto dto, string brCode, decimal userId)
        {
            Validate(dto, brCode);
            if (dto.Id != 0) throw new ArgumentException("Invalid new size.");
            await InTransactionAsync(async () =>
            {
                await _unitOfWork.LockerSizeMaster.LockSizesAsync();
                await CheckNameAsync(dto, brCode);
                await _unitOfWork.LockerSizeMaster.AddLockerSizeAsync(new Locker_Size_Master
                {
                    Id = await _unitOfWork.LockerSizeMaster.NextSizeIdAsync(brCode),
                    Size_Code = dto.SizeCode,
                    Size_Name = dto.SizeName,
                    Deposit_Amount = dto.DepositAmount,
                    Interest_Rate = dto.InterestRate,
                    Rent_Amount = dto.RentAmount,
                    Is_Active = dto.IsActive,
                    Display_Order = dto.DisplayOrder > 0 ? dto.DisplayOrder : await _unitOfWork.LockerSizeMaster.NextDisplayOrderAsync(brCode),
                    BrCode = brCode,
                    Created_By = userId,
                    Created_At = DateTime.Now
                });
            });
        }

        /// <summary>
        /// A size is never deleted: clearing Active retires it. Rent is read live by rent receipts of lockers already
        /// allotted; deposit and interest are copied into an allotment, so they only affect new allotments.
        /// </summary>
        public async Task EditLockerSizeAsync(LockerSizeDto dto, string brCode)
        {
            Validate(dto, brCode);
            if (dto.Id <= 0) throw new ArgumentException("Select an existing size.");
            await InTransactionAsync(async () =>
            {
                await _unitOfWork.LockerSizeMaster.LockSizesAsync();
                var size = await _unitOfWork.LockerSizeMaster.GetLockerSizeAsync(dto.Id, brCode)
                    ?? throw new KeyNotFoundException("Size not found in this branch.");
                await CheckNameAsync(dto, brCode);
                size.Size_Code = dto.SizeCode;
                size.Size_Name = dto.SizeName;
                size.Deposit_Amount = dto.DepositAmount;
                size.Interest_Rate = dto.InterestRate;
                size.Rent_Amount = dto.RentAmount;
                size.Is_Active = dto.IsActive;
                if (dto.DisplayOrder > 0) size.Display_Order = dto.DisplayOrder;
            });
        }

        static void Validate(LockerSizeDto dto, string brCode)
        {
            if (string.IsNullOrWhiteSpace(brCode)) throw new ArgumentException("Branch is required.");
            dto.SizeName = dto.SizeName?.Trim();
            dto.SizeCode = string.IsNullOrWhiteSpace(dto.SizeCode) ? null : dto.SizeCode.Trim();
            var errors = new List<ValidationResult>();
            if (!Validator.TryValidateObject(dto, new ValidationContext(dto), errors, true))
                throw new ArgumentException(string.Join(" ", errors.Select(x => x.ErrorMessage)));
        }

        async Task CheckNameAsync(LockerSizeDto dto, string brCode)
        {
            if (dto.IsActive && await _unitOfWork.LockerSizeMaster.SizeNameExistsAsync(brCode, dto.SizeName!, dto.Id))
                throw new ArgumentException($"An active size named {dto.SizeName} already exists.");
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
    }
}
