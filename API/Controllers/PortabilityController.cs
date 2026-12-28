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
    private const long MaxZipUploadBytes = 100L * 1024L * 1024L;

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

    [HttpGet("export/zip")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Produces("application/zip")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportFullBackupZip(
        CancellationToken cancellationToken = default
    )
    {
        var archive = await portabilityService.ExportFullBackupZipAsync(
            CurrentUserId,
            cancellationToken
        );
        return File(archive.ZipBytes, "application/zip", archive.FileName);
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

    [HttpPost("import/zip")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(100 * 1024 * 1024)]
    [ProducesResponseType(typeof(ImportResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ImportFullBackupZip(
        IFormFile? file,
        [FromForm] bool dryRun = true,
        [FromForm] bool updateExisting = true,
        CancellationToken cancellationToken = default
    )
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid Archive",
                    Detail = "A non-empty backup .zip file is required.",
                }
            );
        }

        if (file.Length > MaxZipUploadBytes)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Archive Too Large",
                    Detail = "Backup ZIP archive exceeds the 100 MB limit.",
                }
            );
        }

        await using var stream = file.OpenReadStream();
        var result = await portabilityService.ImportFullBackupZipAsync(
            CurrentUserId,
            stream,
            dryRun,
            updateExisting,
            cancellationToken
        );
        return Ok(result);
    }
}
