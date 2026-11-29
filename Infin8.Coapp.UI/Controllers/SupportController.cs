using System.Security.Claims;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.UI.Controllers;

[ApiController]
[Authorize]
[Route("api/support")]
public sealed class SupportController(ISupportTicketHandler handler, ILogger<SupportController> logger) : ControllerBase
{
    [HttpGet("tickets")]
    public Task<IActionResult> Tickets([FromQuery] bool supportQueue = false, [FromQuery] bool societyView = false, [FromQuery] string? search = null,
        [FromQuery] string? status = null, [FromQuery] string? category = null,
        [FromQuery] string? priority = null, [FromQuery] decimal? assigneeId = null,
        [FromQuery] string? branch = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 25) =>
        RunAsync(async id => Ok(await handler.ListAsync(id, supportQueue, societyView, search, status,
            category, priority, assigneeId, branch, page, pageSize)));

    [HttpGet("tickets/{id:decimal}")]
    public Task<IActionResult> Ticket(decimal id, [FromQuery] bool supportView = false) =>
        RunAsync(async actor =>
        {
            var detail = await handler.DetailAsync(actor, id, supportView);
            logger.LogInformation("Support ticket {TicketId} read by user {ActorId}; support view: {SupportView}",
                id, actor, supportView);
            return Ok(detail);
        });

    [HttpPost("tickets")]
    public Task<IActionResult> Create([FromBody] SupportTicketCreate request) =>
        RunAsync(async actor =>
        {
            var ticket = await handler.CreateAsync(actor, request);
            return Created($"api/support/tickets/{ticket.Id}", ticket);
        }, mutate: true);

    [HttpPost("tickets/{id:decimal}/{action}")]
    public Task<IActionResult> Act(decimal id, string action, [FromBody] SupportTicketAction request) =>
        RunAsync(async actor => Ok(await handler.ActAsync(actor, id, action, request)), mutate: true);

    [HttpGet("notifications")]
    public Task<IActionResult> Notifications() =>
        RunAsync(async actor => Ok(await handler.NotificationsAsync(actor)));

    [HttpGet("queue-summary")]
    public Task<IActionResult> Summary([FromQuery] string? branch = null) =>
        RunAsync(async actor => Ok(await handler.SummaryAsync(actor, branch)));

    [HttpGet("assignees")]
    public Task<IActionResult> Assignees([FromQuery] string branch) =>
        RunAsync(async actor => Ok(await handler.AssigneesAsync(actor, branch)));

    [HttpPost("notifications/{id:decimal}/read")]
    public Task<IActionResult> Read(decimal id) => RunAsync(async actor =>
    {
        await handler.MarkReadAsync(actor, id);
        return NoContent();
    }, mutate: true);

    private async Task<IActionResult> RunAsync(Func<decimal, Task<IActionResult>> run, bool mutate = false)
    {
        if (mutate && !SameOrigin()) return Forbid();
        if (!decimal.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Unauthorized();
        try { return await run(actorId); }
        catch (SupportTicketException ex) { return StatusCode(ex.StatusCode, ex.Message); }
    }

    private bool SameOrigin()
    {
        var origin = Request.Headers.Origin.ToString();
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && uri.Scheme == Request.Scheme && uri.Authority == Request.Host.Value;
    }
}
