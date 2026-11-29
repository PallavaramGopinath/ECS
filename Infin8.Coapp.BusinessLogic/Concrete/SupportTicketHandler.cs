using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.BusinessLogic;

public sealed class SupportTicketHandler(IUnitOfWork unitOfWork) : ISupportTicketHandler
{
    private readonly IUnitOfWork _unitOfWork = unitOfWork;
    private ISupportTicketRepository Repo => _unitOfWork.SupportTickets;
    private static readonly string[] Categories = ["Login/access", "Member/account", "Loan/deposit",
        "Transaction/day process", "Reports", "Payroll/PF", "General/how-to"];
    private static readonly string[] Priorities = ["P1", "P2", "P3", "P4"];
    private static readonly string[] ActiveStatuses = ["New", "Assigned", "InProgress", "WaitingEmployee", "WaitingVendor", "Reopened"];

    private static bool HasRole(Users user, string role) => (user.Role ?? "")
        .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Contains(role);
    private static bool IsSupport(Users user) => HasRole(user, "SupportAgent") || HasRole(user, "SupportLead");
    private static string Name(Users user) => string.Join(' ', new[] { user.First_Name, user.Last_Name }
        .Where(x => !string.IsNullOrWhiteSpace(x))).Trim() is { Length: > 0 } name ? name : user.Username ?? user.Id.ToString();
    private static SupportTicketException Error(int code, string message) => new(code, message);

    private async Task<Users> ActorAsync(decimal actorId) => await Repo.ActiveUserAsync(actorId)
        ?? throw Error(401, "Your account is inactive or unavailable. Sign in again.");

    private async Task<bool> CanSupportAsync(Users actor, string branch)
    {
        if (!IsSupport(actor)) return false;
        var grants = await Repo.BranchGrantsAsync(actor.Id);
        return (HasRole(actor, "SupportLead") && grants.Contains("*")) || grants.Contains(branch);
    }

    private async Task<Support_Ticket> AccessibleTicketAsync(Users actor, decimal ticketId, bool requireSupport)
    {
        var ticket = await Repo.TicketAsync(ticketId) ?? throw Error(404, "Ticket not found.");
        var support = await CanSupportAsync(actor, ticket.BrCode);
        if (requireSupport ? !support : !support && !(ticket.BrCode == actor.BrCode &&
            (ticket.Reporter_User_Id == actor.Id || HasRole(actor, "Admin"))))
            throw Error(404, "Ticket not found.");
        return ticket;
    }

    public async Task<SupportTicketPage> ListAsync(decimal actorId, bool supportQueue, bool societyView, string? search, string? status,
        string? category, string? priority, decimal? assigneeId, string? branch, int page, int pageSize)
    {
        var actor = await ActorAsync(actorId);
        var grants = supportQueue && IsSupport(actor) ? await Repo.BranchGrantsAsync(actor.Id) : [];
        if (!HasRole(actor, "SupportLead")) grants.Remove("*");
        if (supportQueue && (!IsSupport(actor) || grants.Count == 0)) throw Error(403, "No support branch grant.");
        page = Math.Clamp(page, 1, 100000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var (items, total) = await Repo.ListAsync(actor.Id, actor.BrCode!, societyView && HasRole(actor, "Admin"),
            supportQueue, grants, search, status, category, priority, assigneeId, branch, page, pageSize);
        return new SupportTicketPage { Items = items.Select(Map).ToList(), Total = total, Page = page, PageSize = pageSize };
    }

    public async Task<SupportTicketDetailDto> DetailAsync(decimal actorId, decimal ticketId, bool supportView)
    {
        var actor = await ActorAsync(actorId);
        var ticket = await AccessibleTicketAsync(actor, ticketId, supportView);
        var support = supportView && await CanSupportAsync(actor, ticket.BrCode);
        var messages = await Repo.MessagesAsync(ticket.Id, ticket.BrCode, support);
        var events = support ? await Repo.EventsAsync(ticket.Id, ticket.BrCode) : [];
        var notices = await Repo.TicketNotificationsAsync(ticket.Id, ticket.BrCode, support ? null : actor.Id);
        return new SupportTicketDetailDto
        {
            Ticket = Map(ticket), Description = ticket.Description, Steps = ticket.Steps,
            ExpectedResult = ticket.Expected_Result, ActualResult = ticket.Actual_Result,
            Impact = ticket.Impact, RecordReference = ticket.Record_Reference,
            ResolutionSummary = ticket.Resolution_Summary, ResolutionAt = ticket.Resolution_At,
            DuplicateOfTicketId = ticket.Duplicate_Of_Ticket_Id, CanSupport = support,
            CanReopen = ticket.Reporter_User_Id == actor.Id && ticket.Status == "Resolved" &&
                ticket.Resolution_At >= DateTime.UtcNow.AddDays(-7),
            CanAcknowledge = ticket.Reporter_User_Id == actor.Id && ticket.Status == "Resolved",
            CanWithdraw = ticket.Reporter_User_Id == actor.Id && ticket.Status == "New",
            CanLead = support && HasRole(actor, "SupportLead"),
            CanWork = support && (HasRole(actor, "SupportLead") || ticket.Assignee_User_Id == actor.Id),
            CanClaim = support && ticket.Assignee_User_Id is null && ActiveStatuses.Contains(ticket.Status),
            Messages = messages.Select(x => new SupportMessageDto { Id = x.Id, Author = x.Author_Name_Snapshot,
                Visibility = x.Visibility, Body = x.Body, CreatedAt = x.Created_At }).ToList(),
            Events = events.Select(x => new SupportEventDto { Type = x.Event_Type, Actor = x.Actor_Name_Snapshot,
                OldValue = x.Old_Value, NewValue = x.New_Value, OccurredAt = x.Occurred_At }).ToList(),
            Notifications = notices.Select(MapNotification).ToList()
        };
    }

    public async Task<SupportTicketRow> CreateAsync(decimal actorId, SupportTicketCreate request)
    {
        var actor = await ActorAsync(actorId);
        if (request is null || request.ClientRequestId == Guid.Empty || !Categories.Contains(request.Category) ||
            string.IsNullOrWhiteSpace(request.Module) || request.Module.Length > 80 ||
            string.IsNullOrWhiteSpace(request.Subject) || request.Subject.Trim().Length is < 10 or > 150 ||
            string.IsNullOrWhiteSpace(request.Description) || request.Description.Trim().Length is < 20 or > 5000 ||
            TooLong(request.Steps, 5000) || TooLong(request.ExpectedResult, 2000) ||
            TooLong(request.ActualResult, 2000) || TooLong(request.Impact, 2000) || TooLong(request.RecordReference, 200))
            throw Error(400, "Check the category, module, subject (10–150), description (20–5,000), and optional field lengths.");
        var existing = await Repo.ByRequestIdAsync(actor.Id, request.ClientRequestId);
        if (existing is not null) return Map(existing);
        var now = DateTime.UtcNow;
        var ticket = new Support_Ticket { BrCode = actor.BrCode!, Reporter_User_Id = actor.Id,
            Client_Request_Id = request.ClientRequestId,
            Reporter_Name_Snapshot = Name(actor), Subject = request.Subject.Trim(), Description = request.Description.Trim(),
            Category = request.Category, Module = request.Module.Trim(), Steps = request.Steps?.Trim(),
            Expected_Result = request.ExpectedResult?.Trim(), Actual_Result = request.ActualResult?.Trim(),
            Impact = request.Impact?.Trim(), Record_Reference = request.RecordReference?.Trim(),
            Status = "New", Priority = "P3", Created_At = now, Updated_At = now, Version = 1 };
        _unitOfWork.BeginTransaction();
        try
        {
            Repo.AddTicket(ticket);
            await _unitOfWork.CompleteAsync();
            Repo.Add(NewEvent(ticket, actor, "Created", null, "New", now));
            await _unitOfWork.CompleteAsync();
            _unitOfWork.CommitTransaction();
            return Map(ticket);
        }
        catch (DbUpdateException)
        {
            _unitOfWork.RollBack();
            existing = await Repo.ByRequestIdAsync(actor.Id, request.ClientRequestId);
            if (existing is not null) return Map(existing);
            throw;
        }
        catch { _unitOfWork.RollBack(); throw; }
    }

    public async Task<SupportTicketDetailDto> ActAsync(decimal actorId, decimal ticketId, string action, SupportTicketAction request)
    {
        var actor = await ActorAsync(actorId);
        var ticket = await AccessibleTicketAsync(actor, ticketId, false);
        var support = await CanSupportAsync(actor, ticket.BrCode);
        var lead = support && HasRole(actor, "SupportLead");
        var canWork = support && (lead || ticket.Assignee_User_Id == actor.Id);
        var reporter = actor.Id == ticket.Reporter_User_Id;
        if (request is null || request.Version != ticket.Version) throw Error(409, "Ticket changed. Reload before saving.");
        var now = DateTime.UtcNow;
        var old = ticket.Status;
        string? eventOldValue = null, eventNewValue = null;
        string? publicBody = null;
        string? internalBody = null;
        string eventType;
        decimal? notifyId = null;
        switch (action)
        {
            case "reply":
                if (ticket.Status == "Closed") throw Error(409, "Closed tickets cannot receive replies.");
                publicBody = RequiredBody(request.Body);
                if (support && !canWork) throw Error(403, "Claim this ticket or ask a lead to reassign it.");
                if (!support && !reporter && !HasRole(actor, "Admin")) throw Error(403, "Not allowed.");
                if (reporter && ticket.Status == "WaitingEmployee") ticket.Status = "InProgress";
                notifyId = support || !reporter ? ticket.Reporter_User_Id : ticket.Assignee_User_Id;
                eventType = "PublicReply";
                break;
            case "note":
                if (!canWork) throw Error(403, "Claim this ticket before adding notes.");
                internalBody = RequiredBody(request.Body); eventType = "InternalNote"; break;
            case "claim":
                if (!support || !ActiveStatuses.Contains(ticket.Status) ||
                    (ticket.Assignee_User_Id is not null && ticket.Assignee_User_Id != actor.Id))
                    throw Error(403, "Only an unassigned ticket can be claimed. Ask a lead to reassign it.");
                eventOldValue = ticket.Assignee_User_Id?.ToString();
                ticket.Assignee_User_Id = actor.Id;
                eventNewValue = actor.Id.ToString();
                if (ticket.Status == "New") ticket.Status = "Assigned";
                eventType = "Assigned"; notifyId = ticket.Reporter_User_Id; break;
            case "assign":
                if (!lead || request.AssigneeUserId is null || !ActiveStatuses.Contains(ticket.Status))
                    throw Error(403, "A lead must select an active support user.");
                var assignee = await Repo.ActiveUserAsync(request.AssigneeUserId.Value);
                if (assignee is null || !IsSupport(assignee))
                    throw Error(400, "Select an active support user.");
                var assigneeGrants = await Repo.BranchGrantsAsync(request.AssigneeUserId.Value);
                if (!(HasRole(assignee, "SupportLead") && assigneeGrants.Contains("*")) &&
                    !assigneeGrants.Contains(ticket.BrCode))
                    throw Error(400, "Assignee has no grant for this branch.");
                eventOldValue = ticket.Assignee_User_Id?.ToString();
                ticket.Assignee_User_Id = request.AssigneeUserId;
                eventNewValue = request.AssigneeUserId.Value.ToString();
                if (ticket.Status == "New") ticket.Status = "Assigned";
                eventType = "Assigned"; notifyId = ticket.Reporter_User_Id; break;
            case "triage":
                if (!canWork || !Priorities.Contains(request.Priority) || !Categories.Contains(request.Category))
                    throw Error(400, "Choose a valid priority and category.");
                if (ticket.Priority == "P1" && request.Priority != "P1" && !lead)
                    throw Error(403, "Only a support lead can downgrade P1.");
                eventOldValue = $"{ticket.Priority}; {ticket.Category}";
                ticket.Priority = request.Priority!; ticket.Category = request.Category!;
                eventNewValue = $"{ticket.Priority}; {ticket.Category}";
                eventType = "Triaged"; break;
            case "progress":
                if (!canWork || !ActiveStatuses.Contains(ticket.Status)) throw Error(403, "Cannot change this status.");
                ticket.Status = "InProgress"; eventType = "InProgress"; break;
            case "waiting-employee":
                if (!canWork || !ActiveStatuses.Contains(ticket.Status)) throw Error(403, "Cannot request information.");
                publicBody = RequiredBody(request.Body); ticket.Status = "WaitingEmployee";
                eventType = "WaitingEmployee"; notifyId = ticket.Reporter_User_Id; break;
            case "waiting-vendor":
                if (!canWork || !ActiveStatuses.Contains(ticket.Status)) throw Error(403, "Cannot mark vendor wait.");
                publicBody = RequiredBody(request.Body); ticket.Status = "WaitingVendor";
                eventType = "WaitingVendor"; notifyId = ticket.Reporter_User_Id; break;
            case "resolve":
                if (!canWork || !ActiveStatuses.Contains(ticket.Status)) throw Error(403, "Cannot resolve this ticket.");
                publicBody = RequiredBody(request.Body);
                if (publicBody.Length < 40) throw Error(400, "Describe the fix, employee action, and verification (at least 40 characters).");
                ticket.Resolution_Summary = publicBody; ticket.Resolution_At = now;
                ticket.Status = "Resolved"; eventType = "Resolved"; notifyId = ticket.Reporter_User_Id; break;
            case "acknowledge":
                if (!reporter || ticket.Status != "Resolved") throw Error(403, "Only the reporter can confirm a resolution.");
                ticket.Status = "Closed"; ticket.Closed_At = now; eventType = "Closed"; notifyId = ticket.Assignee_User_Id; break;
            case "reopen":
                if (!(reporter && ticket.Status == "Resolved" && ticket.Resolution_At >= now.AddDays(-7)) &&
                    !(lead && ticket.Status is "Resolved" or "Closed")) throw Error(403, "Reopen window expired or ticket is not resolved.");
                publicBody = RequiredBody(request.Body); ticket.Status = "Reopened";
                ticket.Closed_At = null; eventType = "Reopened"; notifyId = ticket.Assignee_User_Id; break;
            case "withdraw":
                if (!reporter || ticket.Status != "New") throw Error(403, "Only the reporter can withdraw a new ticket.");
                publicBody = RequiredBody(request.Body); ticket.Status = "Closed";
                ticket.Resolution_Summary = "Withdrawn: " + publicBody;
                ticket.Resolution_At = now; ticket.Closed_At = now;
                eventType = "Withdrawn"; notifyId = ticket.Assignee_User_Id; break;
            case "close":
                if (!canWork || ticket.Status == "Closed") throw Error(403, "Cannot close this ticket.");
                if (request.Status is not ("Duplicate" or "Not reproducible" or "Withdrawn"))
                    throw Error(400, "Select a closure reason.");
                publicBody = RequiredBody(request.Body);
                if (request.Status == "Duplicate")
                {
                    if (request.DuplicateOfTicketId is null || request.DuplicateOfTicketId == ticket.Id)
                        throw Error(400, "Select a different primary ticket.");
                    var primary = await AccessibleTicketAsync(actor, request.DuplicateOfTicketId.Value, true);
                    if (primary.BrCode != ticket.BrCode) throw Error(400, "The primary ticket must be in the same branch.");
                    ticket.Duplicate_Of_Ticket_Id = primary.Id;
                }
                ticket.Resolution_Summary = $"{request.Status}: {publicBody}";
                ticket.Resolution_At = now; ticket.Closed_At = now; ticket.Status = "Closed";
                eventType = request.Status; notifyId = ticket.Reporter_User_Id; break;
            default: throw Error(404, "Unknown ticket action.");
        }

        if (support && publicBody is not null && ticket.First_Response_At is null)
            ticket.First_Response_At = now;
        ticket.Updated_At = now;
        ticket.Version++;
        _unitOfWork.BeginTransaction();
        try
        {
            if (publicBody is not null) Repo.Add(NewMessage(ticket, actor, publicBody, "Public", now));
            if (internalBody is not null) Repo.Add(NewMessage(ticket, actor, internalBody, "Internal", now));
            var auditEvent = NewEvent(ticket, actor, eventType, eventOldValue ?? old,
                eventNewValue ?? ticket.Status, now);
            Repo.Add(auditEvent);
            var duplicateEvents = new List<(Support_Ticket Ticket, Support_Event Event)>();
            if (support && publicBody is not null)
            {
                var duplicates = await Repo.LinkedDuplicatesAsync(ticket.Id, ticket.BrCode);
                foreach (var duplicate in duplicates)
                {
                    var update = $"The linked primary ticket TKT-{ticket.Id:00000000} was updated. Current status: {ticket.Status}. Support will share any action needed on this ticket.";
                    Repo.Add(NewMessage(duplicate, actor, update, "Public", now));
                    var linkedEvent = NewEvent(duplicate, actor, "PrimaryUpdated", null, ticket.Status, now);
                    Repo.Add(linkedEvent);
                    duplicate.Updated_At = now;
                    duplicate.Version++;
                    duplicateEvents.Add((duplicate, linkedEvent));
                }
            }
            await _unitOfWork.CompleteAsync();
            if (notifyId is not null && notifyId != actor.Id)
            {
                Repo.Add(new Support_Notification { Ticket_Id = ticket.Id, BrCode = ticket.BrCode,
                    Recipient_User_Id = notifyId.Value, Event_Id = auditEvent.Id, Kind = eventType,
                    Created_At = now, Email_Status = "NotQueued" });
            }
            foreach (var linked in duplicateEvents.Where(x => x.Ticket.Reporter_User_Id != actor.Id))
                Repo.Add(new Support_Notification { Ticket_Id = linked.Ticket.Id,
                    BrCode = linked.Ticket.BrCode, Recipient_User_Id = linked.Ticket.Reporter_User_Id,
                    Event_Id = linked.Event.Id, Kind = "PrimaryUpdated", Created_At = now });
            if ((notifyId is not null && notifyId != actor.Id) || duplicateEvents.Count > 0)
                await _unitOfWork.CompleteAsync();
            _unitOfWork.CommitTransaction();
        }
        catch (DbUpdateConcurrencyException)
        {
            _unitOfWork.RollBack(); throw Error(409, "Ticket changed. Reload before saving.");
        }
        catch { _unitOfWork.RollBack(); throw; }
        return await DetailAsync(actorId, ticketId, support);
    }

    public async Task<List<SupportNotificationDto>> NotificationsAsync(decimal actorId)
    {
        var actor = await ActorAsync(actorId);
        var grants = IsSupport(actor) ? await Repo.BranchGrantsAsync(actor.Id) : [];
        if (!HasRole(actor, "SupportLead")) grants.Remove("*");
        var notifications = await Repo.NotificationsAsync(actorId, actor.BrCode!, HasRole(actor, "Admin"), grants);
        return notifications.Select(MapNotification).ToList();
    }

    public async Task MarkReadAsync(decimal actorId, decimal notificationId)
    {
        var actor = await ActorAsync(actorId);
        var notification = await Repo.NotificationAsync(notificationId, actorId)
            ?? throw Error(404, "Notification not found.");
        var ticket = await AccessibleTicketAsync(actor, notification.Ticket_Id, false);
        if (ticket.BrCode != notification.BrCode) throw Error(404, "Notification not found.");
        notification.Read_At ??= DateTime.UtcNow;
        await _unitOfWork.CompleteAsync();
    }

    public async Task<SupportQueueSummaryDto> SummaryAsync(decimal actorId, string? branch)
    {
        var actor = await ActorAsync(actorId);
        if (!IsSupport(actor)) throw Error(403, "Support access required.");
        var grants = await Repo.BranchGrantsAsync(actor.Id);
        if (!HasRole(actor, "SupportLead")) grants.Remove("*");
        if (grants.Count == 0 || (!string.IsNullOrWhiteSpace(branch) &&
            !grants.Contains("*") && !grants.Contains(branch))) throw Error(403, "No branch grant.");
        return await Repo.SummaryAsync(grants, branch);
    }

    public async Task<List<SupportAssigneeDto>> AssigneesAsync(decimal actorId, string branch)
    {
        var actor = await ActorAsync(actorId);
        if (!HasRole(actor, "SupportLead") || !await CanSupportAsync(actor, branch))
            throw Error(403, "Support lead branch grant required.");
        return await Repo.AssigneesAsync(branch);
    }

    private static bool TooLong(string? value, int max) => value?.Length > max;
    private static string RequiredBody(string? body) => string.IsNullOrWhiteSpace(body) || body.Trim().Length > 5000
        ? throw Error(400, "Enter a message of at most 5,000 characters.") : body.Trim();
    private static SupportTicketRow Map(Support_Ticket x) => new() { Id = x.Id, BrCode = x.BrCode,
        Subject = x.Subject, Module = x.Module, Category = x.Category, Status = x.Status,
        Priority = x.Priority, Reporter = x.Reporter_Name_Snapshot, AssigneeUserId = x.Assignee_User_Id,
        CreatedAt = x.Created_At, UpdatedAt = x.Updated_At, DueFirstResponseAt = x.Due_First_Response_At,
        DueResolutionAt = x.Due_Resolution_At, LastPublicReplyAt = x.LastPublicReplyAt, Version = x.Version };
    private static SupportNotificationDto MapNotification(Support_Notification x) => new()
    {
        Id = x.Id, TicketId = x.Ticket_Id, RecipientUserId = x.Recipient_User_Id,
        Kind = x.Kind, CreatedAt = x.Created_At, IsRead = x.Read_At is not null,
        EmailStatus = x.Email_Status
    };
    private static Support_Message NewMessage(Support_Ticket ticket, Users actor, string body, string visibility, DateTime now) =>
        new() { Ticket_Id = ticket.Id, BrCode = ticket.BrCode, Author_User_Id = actor.Id,
            Author_Name_Snapshot = Name(actor), Body = body, Visibility = visibility, Created_At = now };
    private static Support_Event NewEvent(Support_Ticket ticket, Users actor, string type, string? old, string? value, DateTime now) =>
        new() { Ticket_Id = ticket.Id, BrCode = ticket.BrCode, Actor_User_Id = actor.Id,
            Actor_Name_Snapshot = Name(actor), Event_Type = type, Old_Value = old, New_Value = value, Occurred_At = now };
}
