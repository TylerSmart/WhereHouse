using App.Core.Storage;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace App.Infrastructure.Storage;

public sealed class ImageProcessingService : IImageProcessingService
{
    private static readonly WebpEncoder WebpEncoder = new() { Quality = 80 };

    public Task<ProcessedThumbnailResult?> TryGenerateThumbnailAsync(
        ReadOnlyMemory<byte> sourceBytes,
        string? contentType,
        int maxDimensionPx = 400,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (sourceBytes.IsEmpty)
        {
            return Task.FromResult<ProcessedThumbnailResult?>(null);
        }

        if (
            !string.IsNullOrWhiteSpace(contentType)
            && !contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            && !contentType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase)
        )
        {
            return Task.FromResult<ProcessedThumbnailResult?>(null);
        }

        try
        {
            using var image = Image.Load(sourceBytes.Span);
            var boundedMax = Math.Clamp(maxDimensionPx, 64, 1600);

            image.Mutate(ctx =>
            {
                ctx.AutoOrient();
                if (image.Width > boundedMax || image.Height > boundedMax)
                {
                    ctx.Resize(
                        new ResizeOptions
                        {
                            Mode = ResizeMode.Max,
                            Size = new Size(boundedMax, boundedMax),
                        }
                    );
                }
            });

            using var output = new MemoryStream();
            image.SaveAsWebp(output, WebpEncoder);

            return Task.FromResult<ProcessedThumbnailResult?>(
                new ProcessedThumbnailResult(output.ToArray(), "image/webp", ".webp")
            );
        }
        catch
        {
            // Non-image, unsupported format (e.g., HEIC), or synthetic test payload: degrade gracefully
            return Task.FromResult<ProcessedThumbnailResult?>(null);
        }
    }
}
