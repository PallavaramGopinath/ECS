using System.ComponentModel.DataAnnotations;
using Infin8.Coapp.Models;

namespace Infin8.Coapp.Dto;

/// <summary>A row of <c>lockers</c> on the Locker Master page, with its size and allotment state.</summary>
public class LockerMasterDto
{
    public decimal Id { get; set; }

    [Required(ErrorMessage = "Enter a locker number.")]
    [StringLength(10, ErrorMessage = "Locker number can be at most 10 characters.")]
    public string? LockerNumber { get; set; }

    [Range(typeof(decimal), "1", "999999999999", ErrorMessage = "Select a locker size.")]
    public decimal SizeId { get; set; }
    public string? SizeName { get; set; }
    public bool SizeIsActive { get; set; }
    public double DepositAmount { get; set; }
    public double RentAmount { get; set; }
    public double InterestRate { get; set; }

    [Required(ErrorMessage = "Select a status.")]
    public string? Status { get; set; }
    public string? StatusName { get; set; }

    /// <summary>An allotment of this locker has not been closed.</summary>
    public bool HasActiveAllotment { get; set; }
    /// <summary>The locker has been allotted at least once (open or closed).</summary>
    public bool HasAllotmentHistory { get; set; }
    /// <summary>An allotment of this locker waits in a pending staging line.</summary>
    public bool IsPendingAllotment { get; set; }

    /// <summary>Number, size and status are locked while the locker is allotted or about to be.</summary>
    public bool IsInUse => HasActiveAllotment || IsPendingAllotment;
    /// <summary>Only a locker that was never allotted can be deleted; the others are marked Under Maintenance.</summary>
    public bool CanDelete => !HasAllotmentHistory && !IsPendingAllotment;
}

/// <summary>A row of <c>locker_size_master</c> on the Locker Master page.</summary>
public class LockerSizeDto
{
    public decimal Id { get; set; }

    [StringLength(20, ErrorMessage = "Size code can be at most 20 characters.")]
    public string? SizeCode { get; set; }

    [Required(ErrorMessage = "Enter a size name.")]
    [StringLength(50, ErrorMessage = "Size name can be at most 50 characters.")]
    public string? SizeName { get; set; }

    [Range(0, 999999999, ErrorMessage = "Enter a deposit amount from 0 to 999999999.")]
    public double DepositAmount { get; set; }

    [Range(0, 100, ErrorMessage = "Enter an interest rate from 0 to 100.")]
    public double InterestRate { get; set; }

    [Range(0, 999999999, ErrorMessage = "Enter a rent amount from 0 to 999999999.")]
    public double RentAmount { get; set; }

    public bool IsActive { get; set; } = true;

    [Range(0, 9999, ErrorMessage = "Enter a display order from 0 to 9999.")]
    public int DisplayOrder { get; set; }

    /// <summary>Lockers of the branch that have this size.</summary>
    public int LockerCount { get; set; }
}

/// <summary>Everything the Locker Master page shows; every save returns it refreshed.</summary>
public class LockerMasterDataDto
{
    public List<LockerMasterDto> Lockers { get; set; } = new();
    public List<LockerSizeDto> Sizes { get; set; } = new();
    public List<Locker_Status_Master> Statuses { get; set; } = new();
}
