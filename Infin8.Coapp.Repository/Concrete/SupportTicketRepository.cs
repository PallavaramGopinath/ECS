using Infin8.Coapp.Models;
using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public class SupportTicketRepository : Repository<Support_Ticket>, ISupportTicketRepository
{
    public CSISContext CSISContext => (CSISContext)Context;
    public SupportTicketRepository(DbContext context) : base(context) { }

    public Task<Users?> ActiveUserAsync(decimal id) => CSISContext.Users.AsNoTracking()
        .FirstOrDefaultAsync(x => x.Id == id && x.Is_Active && !x.Is_Account_Closed && x.BrCode != null);

    public Task<List<string>> BranchGrantsAsync(decimal userId) => CSISContext.Support_Agent_Scope.AsNoTracking()
        .Where(x => x.User_Id == userId && x.Revoked_At == null).Select(x => x.BrCode).Distinct().ToListAsync();

    public Task<Support_Ticket?> TicketAsync(decimal id) => CSISContext.Support_Ticket
        .FirstOrDefaultAsync(x => x.Id == id && !x.Ticket_Delete);

    public Task<List<Support_Ticket>> LinkedDuplicatesAsync(decimal primaryId, string branch) =>
        CSISContext.Support_Ticket.Where(x => x.Duplicate_Of_Ticket_Id == primaryId &&
            x.BrCode == branch && !x.Ticket_Delete).ToListAsync();

    public Task<Support_Ticket?> ByRequestIdAsync(decimal reporterId, Guid requestId) =>
        CSISContext.Support_Ticket.AsNoTracking().FirstOrDefaultAsync(x =>
            x.Reporter_User_Id == reporterId && x.Client_Request_Id == requestId && !x.Ticket_Delete);

    public async Task<(List<Support_Ticket> Items, int Total)> ListAsync(decimal actorId, string branch,
        bool societyAdmin, bool support, IReadOnlyCollection<string> grants, string? search,
        string? status, string? category, string? priority, decimal? assigneeId,
        string? branchFilter, int page, int pageSize)
    {
        var query = CSISContext.Support_Ticket.AsNoTracking().Where(x => !x.Ticket_Delete);
        if (support)
        {
            if (!grants.Contains("*")) query = query.Where(x => grants.Contains(x.BrCode));
            if (!string.IsNullOrWhiteSpace(branchFilter)) query = query.Where(x => x.BrCode == branchFilter);
        }
        else query = query.Where(x => x.BrCode == branch && (x.Reporter_User_Id == actorId || societyAdmin));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            if (term.StartsWith("TKT-", StringComparison.OrdinalIgnoreCase) &&
                decimal.TryParse(term[4..], out var ticketId)) query = query.Where(x => x.Id == ticketId);
            else query = query.Where(x => EF.Functions.ILike(x.Subject, $"%{term}%"));
        }
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        if (support)
        {
            if (!string.IsNullOrWhiteSpace(category)) query = query.Where(x => x.Category == category);
            if (!string.IsNullOrWhiteSpace(priority)) query = query.Where(x => x.Priority == priority);
            if (assigneeId.HasValue) query = query.Where(x => x.Assignee_User_Id == assigneeId);
        }
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.Updated_At).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var ids = items.Select(x => x.Id).ToList();
        if (ids.Count > 0)
        {
            var replyTimes = await (from message in CSISContext.Support_Message.AsNoTracking()
                join ticket in query on new { message.Ticket_Id, message.BrCode }
                    equals new { Ticket_Id = ticket.Id, ticket.BrCode }
                where ids.Contains(ticket.Id) && message.Visibility == "Public" && !message.Message_Delete
                group message by ticket.Id into replies
                select new { Id = replies.Key, LastReply = replies.Max(x => x.Created_At) })
                .ToDictionaryAsync(x => x.Id, x => x.LastReply);
            foreach (var item in items)
                if (replyTimes.TryGetValue(item.Id, out var time)) item.LastPublicReplyAt = time;
        }
        return (items, total);
    }

    public Task<List<Support_Message>> MessagesAsync(decimal ticketId, string branch, bool includeInternal) =>
        CSISContext.Support_Message.AsNoTracking()
            .Where(x => x.Ticket_Id == ticketId && x.BrCode == branch && !x.Message_Delete &&
                (includeInternal || x.Visibility == "Public"))
            .OrderBy(x => x.Created_At).ThenBy(x => x.Id).ToListAsync();

    public Task<List<Support_Event>> EventsAsync(decimal ticketId, string branch) =>
        CSISContext.Support_Event.AsNoTracking().Where(x => x.Ticket_Id == ticketId && x.BrCode == branch)
            .OrderBy(x => x.Occurred_At).ThenBy(x => x.Id).ToListAsync();

    public Task<List<Support_Notification>> NotificationsAsync(decimal recipientId, string actorBranch,
        bool societyAdmin, IReadOnlyCollection<string> supportGrants) =>
        (from notice in CSISContext.Support_Notification.AsNoTracking()
         join ticket in CSISContext.Support_Ticket.AsNoTracking()
             on new { notice.Ticket_Id, notice.BrCode } equals new { Ticket_Id = ticket.Id, ticket.BrCode }
         where notice.Recipient_User_Id == recipientId && !ticket.Ticket_Delete &&
             ((ticket.BrCode == actorBranch && (ticket.Reporter_User_Id == recipientId || societyAdmin)) ||
              supportGrants.Contains(ticket.BrCode) || supportGrants.Contains("*"))
         orderby notice.Created_At descending
         select notice).Take(100).ToListAsync();

    public Task<List<Support_Notification>> TicketNotificationsAsync(decimal ticketId, string branch, decimal? recipientId) =>
        CSISContext.Support_Notification.AsNoTracking().Where(x => x.Ticket_Id == ticketId && x.BrCode == branch &&
            (recipientId == null || x.Recipient_User_Id == recipientId))
            .OrderByDescending(x => x.Created_At).Take(100).ToListAsync();

    public Task<Support_Notification?> NotificationAsync(decimal id, decimal recipientId) =>
        CSISContext.Support_Notification.FirstOrDefaultAsync(x => x.Id == id && x.Recipient_User_Id == recipientId);

    public async Task<SupportQueueSummaryDto> SummaryAsync(IReadOnlyCollection<string> grants, string? branch)
    {
        var query = CSISContext.Support_Ticket.AsNoTracking().Where(x => !x.Ticket_Delete);
        if (!grants.Contains("*")) query = query.Where(x => grants.Contains(x.BrCode));
        if (!string.IsNullOrWhiteSpace(branch)) query = query.Where(x => x.BrCode == branch);
        var now = DateTime.UtcNow;
        var recent = now.AddDays(-7);
        var windowStart = now.AddDays(-90);
        var metrics = await query.Where(x => x.Created_At >= windowStart)
            .Select(x => new { x.Created_At, x.First_Response_At, x.Resolution_At, x.Status, x.Category })
            .ToListAsync();
        var resolvedCount = await query.CountAsync(x => x.Resolution_At >= windowStart);
        var reopenedCount = await (from auditEvent in CSISContext.Support_Event.AsNoTracking()
            join ticket in query on new { auditEvent.Ticket_Id, auditEvent.BrCode }
                equals new { Ticket_Id = ticket.Id, ticket.BrCode }
            where auditEvent.Event_Type == "Reopened" && auditEvent.Occurred_At >= windowStart
            select auditEvent.Ticket_Id).Distinct().CountAsync();
        static double? Average(IEnumerable<double> values)
        {
            var items = values.ToList();
            return items.Count == 0 ? null : items.Average();
        }
        return new SupportQueueSummaryDto
        {
            VolumeLast90Days = metrics.Count,
            AverageOpenAgeHours = Average(metrics.Where(x => x.Status != "Closed" && x.Status != "Resolved")
                .Select(x => (now - x.Created_At).TotalHours)),
            AverageFirstResponseHours = Average(metrics.Where(x => x.First_Response_At.HasValue)
                .Select(x => (x.First_Response_At!.Value - x.Created_At).TotalHours)),
            AverageResolutionHours = Average(metrics.Where(x => x.Resolution_At.HasValue)
                .Select(x => (x.Resolution_At!.Value - x.Created_At).TotalHours)),
            ReopenRatePercent = resolvedCount == 0 ? null : Math.Min(100, 100.0 * reopenedCount / resolvedCount),
            New = await query.CountAsync(x => x.Status == "New"),
            Unassigned = await query.CountAsync(x => x.Assignee_User_Id == null && x.Status != "Closed"),
            Waiting = await query.CountAsync(x => x.Status == "WaitingEmployee" || x.Status == "WaitingVendor"),
            HasSlaTargets = await query.AnyAsync(x => x.Due_First_Response_At != null || x.Due_Resolution_At != null),
            Overdue = await query.CountAsync(x => x.Status != "Closed" && x.Status != "Resolved" &&
                ((x.Due_First_Response_At != null && x.First_Response_At == null && x.Due_First_Response_At < now) ||
                 (x.Due_Resolution_At != null && x.Due_Resolution_At < now))),
            RecentlyResolved = await query.CountAsync(x => x.Resolution_At >= recent),
            Categories = metrics.GroupBy(x => x.Category).ToDictionary(g => g.Key, g => g.Count())
        };
    }

    public async Task<List<SupportAssigneeDto>> AssigneesAsync(string branch)
    {
        var users = await (from scope in CSISContext.Support_Agent_Scope.AsNoTracking()
         join user in CSISContext.Users.AsNoTracking() on scope.User_Id equals user.Id
         where scope.Revoked_At == null && (scope.BrCode == branch || scope.BrCode == "*") &&
             user.Is_Active && !user.Is_Account_Closed
         select new { scope.BrCode, user.Id, user.First_Name, user.Last_Name, user.Username, user.Role })
            .Distinct().OrderBy(x => x.Username).ToListAsync();
        return users.Where(x =>
        {
            var roles = (x.Role ?? "").Split(',', StringSplitOptions.TrimEntries |
                StringSplitOptions.RemoveEmptyEntries);
            return (x.BrCode == branch && (roles.Contains("SupportAgent") || roles.Contains("SupportLead"))) ||
                (x.BrCode == "*" && roles.Contains("SupportLead"));
        })
            .GroupBy(x => x.Id).Select(group => group.First())
            .Select(x => new SupportAssigneeDto { Id = x.Id,
                Name = string.Join(' ', new[] { x.First_Name, x.Last_Name }
                    .Where(part => !string.IsNullOrWhiteSpace(part))).Trim() is { Length: > 0 } name
                    ? name : x.Username ?? x.Id.ToString() }).ToList();
    }

    public void AddTicket(Support_Ticket ticket) => CSISContext.Support_Ticket.Add(ticket);
    public void Add(Support_Message message) => CSISContext.Support_Message.Add(message);
    public void Add(Support_Event auditEvent) => CSISContext.Support_Event.Add(auditEvent);
    public void Add(Support_Notification notification) => CSISContext.Support_Notification.Add(notification);
}
