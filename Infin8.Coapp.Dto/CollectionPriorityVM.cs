using System.ComponentModel.DataAnnotations;

namespace Infin8.Coapp.Dto;

public class CollectionPriorityRowVM
{
    public decimal Id { get; set; }
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public long SchemeId { get; set; }
    public int DepositId { get; set; }
    public decimal LedgerId { get; set; }
    public string LedgerName { get; set; } = "";
}

public class CollectionPriorityOptionVM
{
    public string Key { get; set; } = "";
    public string Category { get; set; } = "";
    public string Name { get; set; } = "";
    public List<CollectionPriorityRowVM> Rows { get; set; } = [];
}

public class CollectionPriorityStateVM
{
    public List<CollectionPriorityRowVM> Priorities { get; set; } = [];
    public List<CollectionPriorityOptionVM> Options { get; set; } = [];
    public string Version { get; set; } = "";
}

public class AddCollectionPriorityVM
{
    [Required(ErrorMessage = "Select a priority.")]
    public string OptionKey { get; set; } = "";
    [Range(1, int.MaxValue, ErrorMessage = "Enter a priority number greater than zero.")]
    public int Position { get; set; } = 1;
    [Required]
    public string Version { get; set; } = "";
}
