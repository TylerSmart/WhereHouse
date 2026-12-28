namespace App.Core.Intake;

public sealed record DownloadedThumbnailResult(byte[] Bytes, string ContentType, string FileName);

public interface IThumbnailImportService
{
    Task<DownloadedThumbnailResult?> DownloadValidatedThumbnailAsync(
        string url,
        CancellationToken cancellationToken = default
    );
}
