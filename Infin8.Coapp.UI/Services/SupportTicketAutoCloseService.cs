using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.UI.Services;

public sealed class SupportTicketAutoCloseService(IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<SupportTicketAutoCloseService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Enable after the ticket schema is deployed: SupportTickets__AutoCloseEnabled=true.
        if (!configuration.GetValue("SupportTickets:AutoCloseEnabled", false)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await CloseDueAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Support ticket automatic closure failed."); }
            if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
        }
    }

    private async Task CloseDueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CSISContext>();
        var now = DateTime.UtcNow;
        var cutoff = now.AddDays(-7);
        while (true)
        {
            var tickets = await context.Support_Ticket
                .Where(x => x.Status == "Resolved" && x.Resolution_At <= cutoff && !x.Ticket_Delete)
                .OrderBy(x => x.Resolution_At).Take(100).ToListAsync(cancellationToken);
            if (tickets.Count == 0) return;
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var events = new List<Support_Event>();
            foreach (var ticket in tickets)
            {
                ticket.Status = "Closed";
                ticket.Closed_At = now;
                ticket.Updated_At = now;
                ticket.Version++;
                var auditEvent = new Support_Event { Ticket_Id = ticket.Id, BrCode = ticket.BrCode,
                    Actor_Name_Snapshot = "System", Event_Type = "AutoClosed", Old_Value = "Resolved",
                    New_Value = "Closed", Occurred_At = now };
                events.Add(auditEvent);
                context.Support_Event.Add(auditEvent);
            }
            await context.SaveChangesAsync(cancellationToken);
            for (var i = 0; i < tickets.Count; i++)
                context.Support_Notification.Add(new Support_Notification { Ticket_Id = tickets[i].Id,
                    BrCode = tickets[i].BrCode, Recipient_User_Id = tickets[i].Reporter_User_Id,
                    Event_Id = events[i].Id, Kind = "AutoClosed", Created_At = now });
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            context.ChangeTracker.Clear();
            if (tickets.Count < 100) return;
        }
    }
}
