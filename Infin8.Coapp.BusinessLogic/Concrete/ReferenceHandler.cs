using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using System.ComponentModel.DataAnnotations;

namespace Infin8.Coapp.BusinessLogic
{
    public class ReferenceHandler : IReferenceHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public ReferenceHandler(IUnitOfWork unitOfWork) { _unitOfWork = unitOfWork; }

        public Task<List<Refer_Data>> AddReference(Refer_Data referData) => SaveAsync(referData, true);
        public Task<List<Refer_Data>> EditReference(Refer_Data referData) => SaveAsync(referData, false);

        private async Task<List<Refer_Data>> SaveAsync(Refer_Data data, bool create)
        {
            if (string.IsNullOrWhiteSpace(data.BrCode)) throw new ArgumentException("Branch is required.");
            if (!ReferenceTypes.Names.ContainsKey(data.ReferType)) throw new ArgumentException("Select a valid reference type.");
            data.ReferName = data.ReferName?.Trim();
            data.ReferNotes = data.ReferNotes?.Trim();
            var errors = new List<ValidationResult>();
            if (!Validator.TryValidateObject(data, new ValidationContext(data), errors, true))
                throw new ArgumentException(string.Join(" ", errors.Select(x => x.ErrorMessage)));
            if (create && (data.ReferId != 0 || data.ReferDelete)) throw new ArgumentException("Invalid new reference.");
            if (!create && data.ReferId <= 0) throw new ArgumentException("Select an existing reference.");
            data.ReferFactoryRecovery = data.ReferType == 3 && data.ReferFactoryRecovery;

            _unitOfWork.BeginTransaction();
            try
            {
                await _unitOfWork.References.LockReferencesAsync();
                if (create) await _unitOfWork.References.AddReference(data);
                else await _unitOfWork.References.EditReference(data);
                await _unitOfWork.CompleteAsync();
                _unitOfWork.CommitTransaction();
            }
            catch
            {
                _unitOfWork.RollBack();
                throw;
            }
            return await _unitOfWork.References.GetReferences(data.BrCode);
        }

        public Task<List<DropdownItem>> GetReferenceItems(int refType, string brCode, bool factoryRec) =>
            _unitOfWork.References.GetReferenceItems(refType, brCode, factoryRec);

        public Task<List<Refer_Data>> GetReferences(string brCode) => _unitOfWork.References.GetReferences(brCode);
    }
}
