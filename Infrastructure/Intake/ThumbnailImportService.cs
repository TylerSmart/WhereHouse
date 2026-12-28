using App.Core.Exceptions;
using App.Core.Intake;
using App.Core.Network;

namespace App.Infrastructure.Intake;

public sealed class ThumbnailImportService(HttpClient httpClient) : IThumbnailImportService
{
    private const int MaxThumbnailBytes = 5 * 1024 * 1024;
    private const int MaxRedirects = 3;

    private static readonly HashSet<string> AllowedImageContentTypes = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "image/jpeg",
        "image/jpg",
        "image/png",
        "image/webp",
        "image/gif",
        "image/avif",
    };

    public async Task<DownloadedThumbnailResult?> DownloadValidatedThumbnailAsync(
        string url,
        CancellationToken cancellationToken = default
    )
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var currentUri))
        {
            throw new DomainValidationException(
                "Thumbnail URL must be a valid HTTPS URL.",
                "Invalid thumbnail URL"
            );
        }

        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            var guardError = await OutboundNetworkGuard.ValidateOutboundUriAsync(
                currentUri,
                requireHttps: true,
                allowPrivateNetwork: false,
                cancellationToken
            );
            if (guardError is not null)
            {
                throw new DomainValidationException(guardError, "Unsafe thumbnail URL rejected");
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                using var response = await httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken
                );

                var status = (int)response.StatusCode;
                if (status is >= 300 and < 400 && response.Headers.Location is not null)
                {
                    currentUri = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location
                        : new Uri(currentUri, response.Headers.Location);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (
                    string.IsNullOrWhiteSpace(mediaType)
                    || !AllowedImageContentTypes.Contains(mediaType)
                )
                {
                    return null;
                }

                if (
                    response.Content.Headers.ContentLength.HasValue
                    && response.Content.Headers.ContentLength.Value > MaxThumbnailBytes
                )
                {
                    return null;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(
                    cancellationToken
                );
                using var ms = new MemoryStream();
                var buffer = new byte[16 * 1024];
                int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (ms.Length + read > MaxThumbnailBytes)
                    {
                        return null;
                    }
                    ms.Write(buffer, 0, read);
                }

                if (ms.Length == 0)
                {
                    return null;
                }

                var normalizedType = mediaType.Equals(
                    "image/jpg",
                    StringComparison.OrdinalIgnoreCase
                )
                    ? "image/jpeg"
                    : mediaType.ToLowerInvariant();
                var ext = normalizedType switch
                {
                    "image/png" => ".png",
                    "image/webp" => ".webp",
                    "image/gif" => ".gif",
                    "image/avif" => ".avif",
                    _ => ".jpg",
                };

                return new DownloadedThumbnailResult(
                    ms.ToArray(),
                    normalizedType,
                    $"barcode-cover{ext}"
                );
            }
            catch (DomainValidationException)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }

        return null;
    }
}
