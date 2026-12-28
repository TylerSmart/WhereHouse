using System.Security.Claims;
using App.API.Http;
using App.Core.Exceptions;
using App.Core.Intake;
using App.Core.Items;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("intake")]
[Authorize]
public sealed class IntakeController(
    IBarcodeLookupService barcodeLookupService,
    IRapidIntakeService rapidIntakeService,
    IVisionIntakeService? visionIntakeService = null
) : ControllerBase
{
    private Guid CurrentUserId =>
        Guid.TryParse(
            User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value,
            out var id
        )
            ? id
            : throw new UnauthorizedAccessException();

    [HttpGet("barcode/{*barcode}")]
    [ProducesResponseType(typeof(BarcodeProductLookupDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> LookupBarcode(
        string? barcode,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Empty Barcode",
                    Detail = "Barcode parameter cannot be empty.",
                }
            );
        }

        var result = await barcodeLookupService.LookupBarcodeAsync(
            CurrentUserId,
            barcode,
            cancellationToken
        );

        return Ok(result);
    }

    [HttpPost("rapid")]
    [ProducesResponseType(typeof(ItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateRapidItem(
        [FromBody] RapidIntakeItemRequest request,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var item = await rapidIntakeService.CreateRapidItemAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return StatusCode(StatusCodes.Status201Created, item);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ArgumentException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid Request",
                    Detail = ex.Message,
                }
            );
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Resource Not Found",
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ProblemDetails
                {
                    Status = StatusCodes.Status403Forbidden,
                    Title = "Forbidden",
                    Detail = "You do not have permission to access the target location or item.",
                }
            );
        }
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("rapid-batch")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(RapidBatchIntakeResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateRapidBatch(
        [FromBody] RapidBatchIntakeRequest request,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var result = await rapidIntakeService.CreateRapidBatchAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return Ok(result);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ArgumentException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid Request",
                    Detail = ex.Message,
                }
            );
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Resource Not Found",
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ProblemDetails
                {
                    Status = StatusCodes.Status403Forbidden,
                    Title = "Forbidden",
                    Detail =
                        "You do not have permission to access the specified location or category.",
                }
            );
        }
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpGet("vision/status")]
    [ProducesResponseType(typeof(VisionStatusDto), StatusCodes.Status200OK)]
    public IActionResult GetVisionStatus()
    {
        if (visionIntakeService is null)
        {
            return Ok(
                new VisionStatusDto(
                    false,
                    "Disabled",
                    null,
                    "Vision intake service is not configured."
                )
            );
        }

        return Ok(visionIntakeService.GetStatus());
    }

    [HttpPost("vision/bin-scan")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType(typeof(VisionScanResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> ScanBinPhoto(
        IFormFile? file,
        CancellationToken cancellationToken = default
    ) => AnalyzeVisionPhotoAsync(file, VisionScanMode.BinScan, cancellationToken);

    [HttpPost("vision/receipt-scan")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType(typeof(VisionScanResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> ScanReceiptOrNameplate(
        IFormFile? file,
        [FromQuery] bool nameplate = false,
        CancellationToken cancellationToken = default
    ) =>
        AnalyzeVisionPhotoAsync(
            file,
            nameplate ? VisionScanMode.NameplateScan : VisionScanMode.ReceiptScan,
            cancellationToken
        );

    private async Task<IActionResult> AnalyzeVisionPhotoAsync(
        IFormFile? file,
        VisionScanMode mode,
        CancellationToken cancellationToken
    )
    {
        if (visionIntakeService is null)
        {
            return Ok(
                new VisionScanResponseDto(
                    false,
                    "Disabled",
                    mode,
                    [],
                    "Vision intake service is not configured."
                )
            );
        }

        if (file is null || file.Length == 0)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Missing Photo",
                    Detail = "Please upload a non-empty image file.",
                }
            );
        }

        if (file.Length > 8 * 1024 * 1024)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "File Too Large",
                    Detail = "Photo must be 8 MB or smaller.",
                }
            );
        }

        await using var ms = new MemoryStream();
        await file.OpenReadStream().CopyToAsync(ms, cancellationToken);
        var result = await visionIntakeService.AnalyzeImageAsync(
            ms.ToArray(),
            file.ContentType,
            mode,
            cancellationToken
        );
        return Ok(result);
    }
}
