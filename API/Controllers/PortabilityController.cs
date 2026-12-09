using System.Security.Claims;
using System.Text;
using App.API.Http;
using App.Core.Portability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("portability")]
[Authorize]
public sealed class PortabilityController(IDataPortabilityService portabilityService)
    : ControllerBase
{
    private Guid CurrentUserId =>
        Guid.TryParse(
            User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value,
            out var id
        )
            ? id
            : throw new UnauthorizedAccessException();

    [HttpGet("export/json")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(WhereHouseExportBundleDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportJson(CancellationToken cancellationToken = default)
    {
        var bundle = await portabilityService.ExportJsonBundleAsync(
            CurrentUserId,
            cancellationToken
        );
        return Ok(bundle);
    }

    [HttpGet("export/csv")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Produces("text/csv")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportCsv(
        [FromQuery] PortabilityEntityType entityType = PortabilityEntityType.Items,
        CancellationToken cancellationToken = default
    )
    {
        var csv = await portabilityService.ExportCsvAsync(
            CurrentUserId,
            entityType,
            cancellationToken
        );

        var bytes = Encoding.UTF8.GetBytes(csv);
        var filename =
            $"wherehouse-{entityType.ToString().ToLowerInvariant()}-{DateTime.UtcNow:yyyyMMddHHmmss}.csv";

        return File(bytes, "text/csv", filename);
    }

    [HttpPost("import/json")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [RequestSizeLimit(25 * 1024 * 1024)]
    [ProducesResponseType(typeof(ImportResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ImportJson(
        [FromBody] JsonImportRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var result = await portabilityService.ImportJsonBundleAsync(
            CurrentUserId,
            request,
            cancellationToken
        );
        return Ok(result);
    }

    [HttpPost("import/csv")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [RequestSizeLimit(25 * 1024 * 1024)]
    [ProducesResponseType(typeof(ImportResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ImportCsv(
        [FromBody] CsvImportRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var result = await portabilityService.ImportCsvAsync(
            CurrentUserId,
            request,
            cancellationToken
        );
        return Ok(result);
    }
}
