namespace App.Core.Storage;

public sealed record ProcessedThumbnailResult(
    byte[] Bytes,
    string ContentType,
    string FileExtension
);

public interface IImageProcessingService
{
    Task<ProcessedThumbnailResult?> TryGenerateThumbnailAsync(
        ReadOnlyMemory<byte> sourceBytes,
        string? contentType,
        int maxDimensionPx = 400,
        CancellationToken cancellationToken = default
    );
}
