namespace App.Core.Locations;

public interface ILocationService
{
    Task<IReadOnlyList<LocationTreeNodeDto>> GetLocationTreeAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<LocationNodeDto>> GetLocationNodesAsync(
        Guid userId,
        Guid? parentId = null,
        bool includeAllDepths = false,
        string? search = null,
        CancellationToken cancellationToken = default
    );

    Task<LocationNodeDto?> GetLocationNodeByIdAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<LocationNodeDto> CreateLocationNodeAsync(
        Guid userId,
        CreateLocationNodeRequest request,
        CancellationToken cancellationToken = default
    );

    Task<LocationNodeDto?> UpdateLocationNodeAsync(
        Guid userId,
        Guid id,
        UpdateLocationNodeRequest request,
        CancellationToken cancellationToken = default
    );

    Task<LocationNodeDto?> MoveLocationNodeAsync(
        Guid userId,
        Guid id,
        MoveLocationNodeRequest request,
        CancellationToken cancellationToken = default
    );

    Task<LocationNodeDto?> UpdateLocationPinAsync(
        Guid userId,
        Guid id,
        UpdateLocationPinRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteLocationNodeAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<LocationNodeDto?> UploadCoverPhotoAsync(
        Guid userId,
        Guid locationId,
        Stream fileStream,
        string fileName,
        string contentType,
        long fileSizeBytes,
        CancellationToken cancellationToken = default
    );

    Task<(Stream Content, string ContentType, string FileName)?> GetCoverPhotoAsync(
        Guid userId,
        Guid locationId,
        bool thumbnail = false,
        CancellationToken cancellationToken = default
    );

    Task<LocationNodeDto?> DeleteCoverPhotoAsync(
        Guid userId,
        Guid locationId,
        CancellationToken cancellationToken = default
    );
}
