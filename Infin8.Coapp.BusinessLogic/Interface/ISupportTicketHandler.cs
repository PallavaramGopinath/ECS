using Infin8.Coapp.Dto;

namespace Infin8.Coapp.BusinessLogic;

public interface ISupportTicketHandler
{
    Task<SupportTicketPage> ListAsync(decimal actorId, bool supportQueue, bool societyView, string? search, string? status,
        string? category, string? priority, decimal? assigneeId, string? branch, int page, int pageSize);
    Task<SupportTicketDetailDto> DetailAsync(decimal actorId, decimal ticketId, bool supportView);
    Task<SupportTicketRow> CreateAsync(decimal actorId, SupportTicketCreate request);
    Task<SupportTicketDetailDto> ActAsync(decimal actorId, decimal ticketId, string action, SupportTicketAction request);
    Task<List<SupportNotificationDto>> NotificationsAsync(decimal actorId);
    Task MarkReadAsync(decimal actorId, decimal notificationId);
    Task<SupportQueueSummaryDto> SummaryAsync(decimal actorId, string? branch);
    Task<List<SupportAssigneeDto>> AssigneesAsync(decimal actorId, string branch);
}

public sealed class SupportTicketException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
