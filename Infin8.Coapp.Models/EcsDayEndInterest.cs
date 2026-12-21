using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Infin8.Coapp.Models;

[Table("ecs_interest_coverage")]
public sealed class EcsInterestCoverage
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public long Stream_Id { get; set; }
    public string Product { get; set; } = "";
    public decimal Account_Id { get; set; }
    public decimal Member_Id { get; set; }
    public string Head { get; set; } = "";
    public string Direction { get; set; } = "";
    public DateOnly Opening_Date { get; set; }
    public DateOnly First_Uncovered { get; set; }
    public DateOnly Anchor_Date { get; set; }
    public decimal Exact_Accumulated { get; set; }
    public decimal Posted_Target { get; set; }
    public decimal Opening_Unpaid { get; set; }
    public decimal Opening_Due { get; set; }
    [Column(TypeName = "jsonb")]
    public string Inputs { get; set; } = "";
    public string Rule_Version { get; set; } = "";
    public long Version { get; set; }
    public decimal? Reconciled_By { get; set; }
    [Column(TypeName = "timestamp without time zone")]
    public DateTime? Reconciled_At { get; set; }
}

[Table("ecs_interest_event")]
public sealed class EcsInterestEvent
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public long Stream_Id { get; set; }
    public long Event_Id { get; set; }
    public string Kind { get; set; } = "";
    public DateOnly BusinessDate { get; set; }
    public decimal Yr_Id { get; set; }
    public decimal Usr_Id { get; set; }
    public DateOnly Period_Start { get; set; }
    public DateOnly Period_End { get; set; }
    public DateOnly Anchor_Date { get; set; }
    public DateOnly? Due_Date { get; set; }
    public DateOnly? Overdue_Date { get; set; }
    public string Rule_Version { get; set; } = "";
    public string Source { get; set; } = "";
    public string Source_Ref { get; set; } = "";
    [Column(TypeName = "jsonb")]
    public string Inputs { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal Exact_Target { get; set; }
    public decimal Posted_Target { get; set; }
    public string? Ledger_Type { get; set; }
    public decimal? Ledger_Id { get; set; }
    public string Head { get; set; } = "";
    public long? Corrects { get; set; }
    public string? Reason { get; set; }
    public decimal? Approved_By { get; set; }
}

[Table("ecs_interest_allocation")]
public sealed class EcsInterestAllocation
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public long Stream_Id { get; set; }
    public long Event_Id { get; set; }
    public long Allocation_Id { get; set; }
    public string Kind { get; set; } = "";
    public DateOnly Period_Start { get; set; }
    public DateOnly Period_End { get; set; }
    public DateOnly Effective_Date { get; set; }
    public DateOnly Due_Date { get; set; }
    public string Destination_Type { get; set; } = "";
    public decimal Destination_Id { get; set; }
    public decimal? Demand_Id { get; set; }
    public decimal? Detail_Id { get; set; }
    public decimal Amount { get; set; }
    public long? Reverses { get; set; }
    public string? Reason { get; set; }
    public decimal Usr_Id { get; set; }
    public decimal? Approved_By { get; set; }
}

[Table("ecs_day_end_summary")]
public sealed class EcsDayEndSummary
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public DateOnly BusinessDate { get; set; }
    public decimal Yr_Id { get; set; }
    public decimal Usr_Id { get; set; }
    public DateOnly Cutoff { get; set; }
    [Column(TypeName = "timestamp without time zone")]
    public DateTime Completed_At { get; set; }
    public string Rule_Version { get; set; } = "";
    public string Outcome { get; set; } = "";
    public long Account_Count { get; set; }
    [Column(TypeName = "jsonb")]
    public string Head_Counts { get; set; } = "";
    public decimal Payable_Ordinary { get; set; }
    public decimal Payable_Penal { get; set; }
    public decimal Payable_Correction { get; set; }
    public decimal Payable_Total { get; set; }
    public decimal Receivable_Ordinary { get; set; }
    public decimal Receivable_Penal { get; set; }
    public decimal Receivable_Correction { get; set; }
    public decimal Receivable_Total { get; set; }
    public decimal? Annual_Yr_Id { get; set; }
    [Column(TypeName = "jsonb")]
    public string? Year_Reconciliation { get; set; }
    public decimal? Replaced_Id { get; set; }
    public decimal? Final_Id { get; set; }
    public DateOnly? Due_Date { get; set; }
    public DateOnly? Next_Date { get; set; }
    public long Member_Count { get; set; }
    public long Office_Count { get; set; }
    public decimal Gross { get; set; }
    public decimal Excluded { get; set; }
    public decimal Projected { get; set; }
    public decimal Salary_Total { get; set; }
    [Column(TypeName = "jsonb")]
    public string Response { get; set; } = "";
}

[Table("ecs41_correction")]
public sealed class Ecs41Correction
{
    [MaxLength(11)]
    public string BrCode { get; set; } = "";
    public long Correction_Id { get; set; }
    public string Original_Type { get; set; } = "";
    public decimal Original_Id { get; set; }
    public string Replacement_Type { get; set; } = "";
    public decimal Replacement_Id { get; set; }
    public DateOnly Effective_Date { get; set; }
    public string Reason { get; set; } = "";
    public decimal Requested_By { get; set; }
    public decimal Approved_By { get; set; }
    [Column(TypeName = "timestamp without time zone")]
    public DateTime Approved_At { get; set; }
    [Column(TypeName = "jsonb")]
    public string Impacts { get; set; } = "";
}
