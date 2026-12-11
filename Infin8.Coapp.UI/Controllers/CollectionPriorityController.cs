using System.ComponentModel.DataAnnotations;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.UI.Controllers;
using Infin8.Coapp.Utility.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infin8.Coapp.API.Controllers;

[ApiController]
[Route("api/collectionpriority")]
[Authorize(Roles = "Admin")]
public class CollectionPriorityController(IMemCollectionPriorityHandler handler, IGeneralHandler general,
    ILogger<CollectionPriorityController> logger) : ControllerBase
{
    private async Task<bool> IsEcsAsync(string? brCode) => !string.IsNullOrWhiteSpace(brCode) &&
        (await general.GetSocietyData(brCode))?.Bank_Type.ToInstitutionType() == InstitutionType.ECS;

    [HttpGet]
    public async Task<ActionResult<CollectionPriorityStateVM>> Get()
    {
        var user = this.GetUserInfoDto();
        if (!await IsEcsAsync(user.BrCode)) return StatusCode(403, "Collection priorities are available only to ECS societies.");
        return Ok(await handler.GetStateAsync(user.BrCode!));
    }

    [HttpPost]
    public async Task<ActionResult> Add(AddCollectionPriorityVM request)
    {
        var user = this.GetUserInfoDto();
        if (!await IsEcsAsync(user.BrCode)) return StatusCode(403, "Collection priorities are available only to ECS societies.");
        try
        {
            await handler.AddAsync(request, user.BrCode!, user.UserId);
            return Ok();
        }
        catch (ValidationException ex) { return BadRequest(ex.Message); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unable to add a collection priority for branch {BrCode}", user.BrCode);
            return StatusCode(500, "The priority could not be saved. Refresh the list and try again.");
        }
    }
}
