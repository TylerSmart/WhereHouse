using System.Security.Claims;
using App.Core.Integrations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using AppAuthSchemes = App.API.Authentication.AuthenticationServiceCollectionExtensions;

namespace App.API.Controllers;

[ApiController]
[Route("integrations")]
[Authorize(
    AuthenticationSchemes = $"{AppAuthSchemes.LocalJwtScheme},{AppAuthSchemes.McpPatScheme}"
)]
public sealed class IntegrationsController(
    IHomeAssistantIntegrationService homeAssistantIntegrationService
) : ControllerBase
{
    [HttpGet("home-assistant/summary")]
    [ProducesResponseType<HomeAssistantSummaryDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHomeAssistantSummary(
        CancellationToken cancellationToken = default
    )
    {
        var userId = GetCurrentUserId();
        var summary = await homeAssistantIntegrationService.GetSummaryAsync(
            userId,
            cancellationToken
        );
        return Ok(summary);
    }

    private Guid GetCurrentUserId()
    {
        var rawId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(rawId, out var userId)
            ? userId
            : throw new UnauthorizedAccessException();
    }
}
