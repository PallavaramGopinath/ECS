using Infin8.Coapp.Models;
using Infin8.Coapp.Dto;

namespace Infin8.Coapp.Repository;

public interface ISupportTicketRepository
{
    Task<Users?> ActiveUserAsync(decimal id);
    Task<List<string>> BranchGrantsAsync(decimal userId);
    Task<Support_Ticket?> TicketAsync(decimal id);
    Task<List<Support_Ticket>> LinkedDuplicatesAsync(decimal primaryId, string branch);
    Task<Support_Ticket?> ByRequestIdAsync(decimal reporterId, Guid requestId);
    Task<(List<Support_Ticket> Items, int Total)> ListAsync(decimal actorId, string branch,
        bool societyAdmin, bool support, IReadOnlyCollection<string> grants, string? search,
        string? status, string? category, string? priority, decimal? assigneeId,
        string? branchFilter, int page, int pageSize);
    Task<List<Support_Message>> MessagesAsync(decimal ticketId, string branch, bool includeInternal);
    Task<List<Support_Event>> EventsAsync(decimal ticketId, string branch);
    Task<List<Support_Notification>> NotificationsAsync(decimal recipientId, string actorBranch,
        bool societyAdmin, IReadOnlyCollection<string> supportGrants);
    Task<List<Support_Notification>> TicketNotificationsAsync(decimal ticketId, string branch, decimal? recipientId);
    Task<Support_Notification?> NotificationAsync(decimal id, decimal recipientId);
    Task<SupportQueueSummaryDto> SummaryAsync(IReadOnlyCollection<string> grants, string? branch);
    Task<List<SupportAssigneeDto>> AssigneesAsync(string branch);
    void AddTicket(Support_Ticket ticket);
    void Add(Support_Message message);
    void Add(Support_Event auditEvent);
    void Add(Support_Notification notification);
}
