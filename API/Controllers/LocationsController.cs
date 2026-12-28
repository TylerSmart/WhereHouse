using System.Security.Claims;
using App.API.Http;
using App.Core.Exceptions;
using App.Core.Locations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("locations")]
[Authorize]
public sealed class LocationsController(ILocationService locationService) : ControllerBase
{
    private Guid CurrentUserId =>
        Guid.TryParse(
            User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value,
            out var id
        )
            ? id
            : throw new UnauthorizedAccessException();

    [HttpGet("tree")]
    [ProducesResponseType(typeof(IReadOnlyList<LocationTreeNodeDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLocationTree(CancellationToken cancellationToken)
    {
        var tree = await locationService.GetLocationTreeAsync(CurrentUserId, cancellationToken);
        return Ok(tree);
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<LocationNodeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetLocationNodes(
        [FromQuery] Guid? parentId,
        [FromQuery] bool includeAllDepths = false,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var nodes = await locationService.GetLocationNodesAsync(
                CurrentUserId,
                parentId,
                includeAllDepths,
                search,
                cancellationToken
            );
            return Ok(nodes);
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not Found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(LocationNodeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetLocationNodeById(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var node = await locationService.GetLocationNodeByIdAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return node is not null ? Ok(node) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPost]
    [ProducesResponseType(typeof(LocationNodeDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateLocationNode(
        [FromBody] CreateLocationNodeRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var node = await locationService.CreateLocationNodeAsync(
                CurrentUserId,
                request,
                cancellationToken
            );
            return CreatedAtAction(nameof(GetLocationNodeById), new { id = node.Id }, node);
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not Found",
                    Detail = ex.Message,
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

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(LocationNodeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateLocationNode(
        Guid id,
        [FromBody] UpdateLocationNodeRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var node = await locationService.UpdateLocationNodeAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return node is not null ? Ok(node) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPatch("{id:guid}/move")]
    [ProducesResponseType(typeof(LocationNodeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> MoveLocationNode(
        Guid id,
        [FromBody] MoveLocationNodeRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var node = await locationService.MoveLocationNodeAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return node is not null ? Ok(node) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not Found",
                    Detail = ex.Message,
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

    [HttpPatch("{id:guid}/pin")]
    [ProducesResponseType(typeof(LocationNodeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateLocationPin(
        Guid id,
        [FromBody] UpdateLocationPinRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var node = await locationService.UpdateLocationPinAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return node is not null ? Ok(node) : NotFound();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid Pin Coordinates",
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpDelete("{id:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteLocationNode(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var deleted = await locationService.DeleteLocationNodeAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return deleted ? NoContent() : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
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

    [HttpPost("{id:guid}/cover-photo")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [RequestSizeLimit(15 * 1024 * 1024)]
    [ProducesResponseType(typeof(LocationNodeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadCoverPhoto(
        Guid id,
        IFormFile file,
        CancellationToken cancellationToken
    )
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid file",
                    Detail = "A valid file must be uploaded.",
                }
            );
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var updated = await locationService.UploadCoverPhotoAsync(
                CurrentUserId,
                id,
                stream,
                file.FileName,
                file.ContentType,
                file.Length,
                cancellationToken
            );

            return updated is not null ? Ok(updated) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpGet("{id:guid}/cover-photo")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCoverPhoto(
        Guid id,
        [FromQuery] bool thumbnail = false,
        [FromQuery] bool inline = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var result = await locationService.GetCoverPhotoAsync(
                CurrentUserId,
                id,
                thumbnail,
                cancellationToken
            );
            if (result is null)
            {
                return NotFound();
            }

            if (thumbnail || inline)
            {
                Response.Headers.CacheControl = "private, max-age=86400";
                return File(result.Value.Content, result.Value.ContentType);
            }

            return File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpDelete("{id:guid}/cover-photo")]
    [ProducesResponseType(typeof(LocationNodeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteCoverPhoto(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var updated = await locationService.DeleteCoverPhotoAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return updated is not null ? Ok(updated) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }
}
