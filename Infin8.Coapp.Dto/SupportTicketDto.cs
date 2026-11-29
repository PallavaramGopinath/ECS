namespace Infin8.Coapp.Dto;

public sealed class SupportTicketCreate
{
    public Guid ClientRequestId { get; set; }
    public string Category { get; set; } = "";
    public string Module { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Steps { get; set; }
    public string? ExpectedResult { get; set; }
    public string? ActualResult { get; set; }
    public string? Impact { get; set; }
    public string? RecordReference { get; set; }
}
public sealed class SupportTicketAction
{
    public int Version { get; set; }
    public string? Body { get; set; }
    public string? Status { get; set; }
    public string? Priority { get; set; }
    public string? Category { get; set; }
    public decimal? AssigneeUserId { get; set; }
    public decimal? DuplicateOfTicketId { get; set; }
}
public sealed class SupportTicketRow
{
    public decimal Id { get; set; }
    public string Reference => $"TKT-{Id:00000000}";
    public string BrCode { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Module { get; set; } = "";
    public string Category { get; set; } = "";
    public string Status { get; set; } = "";
    public string Priority { get; set; } = "";
    public string Reporter { get; set; } = "";
    public decimal? AssigneeUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? LastPublicReplyAt { get; set; }
    public DateTime? DueFirstResponseAt { get; set; }
    public DateTime? DueResolutionAt { get; set; }
    public int Version { get; set; }
}
public sealed class SupportMessageDto
{
    public decimal Id { get; set; }
    public string Author { get; set; } = "";
    public string Visibility { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
public sealed class SupportEventDto
{
    public string Type { get; set; } = "";
    public string? Actor { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTime OccurredAt { get; set; }
}
public sealed class SupportTicketDetailDto
{
    public SupportTicketRow Ticket { get; set; } = new();
    public string Description { get; set; } = "";
    public string? Steps { get; set; }
    public string? ExpectedResult { get; set; }
    public string? ActualResult { get; set; }
    public string? Impact { get; set; }
    public string? RecordReference { get; set; }
    public string? ResolutionSummary { get; set; }
    public DateTime? ResolutionAt { get; set; }
    public decimal? DuplicateOfTicketId { get; set; }
    public List<SupportMessageDto> Messages { get; set; } = [];
    public List<SupportEventDto> Events { get; set; } = [];
    public List<SupportNotificationDto> Notifications { get; set; } = [];
    public bool CanSupport { get; set; }
    public bool CanReopen { get; set; }
    public bool CanAcknowledge { get; set; }
    public bool CanWithdraw { get; set; }
    public bool CanLead { get; set; }
    public bool CanWork { get; set; }
    public bool CanClaim { get; set; }
}
public sealed class SupportTicketPage
{
    public List<SupportTicketRow> Items { get; set; } = [];
    public int Total { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}
public sealed class SupportNotificationDto
{
    public decimal Id { get; set; }
    public decimal TicketId { get; set; }
    public decimal RecipientUserId { get; set; }
    public string Kind { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public bool IsRead { get; set; }
    public string EmailStatus { get; set; } = "";
}
public sealed class SupportQueueSummaryDto
{
    public int VolumeLast90Days { get; set; }
    public double? AverageOpenAgeHours { get; set; }
    public double? AverageFirstResponseHours { get; set; }
    public double? AverageResolutionHours { get; set; }
    public double? ReopenRatePercent { get; set; }
    public int New { get; set; }
    public int Unassigned { get; set; }
    public int Waiting { get; set; }
    public int Overdue { get; set; }
    public bool HasSlaTargets { get; set; }
    public int RecentlyResolved { get; set; }
    public Dictionary<string, int> Categories { get; set; } = [];
}
public sealed class SupportAssigneeDto
{
    public decimal Id { get; set; }
    public string Name { get; set; } = "";
}
