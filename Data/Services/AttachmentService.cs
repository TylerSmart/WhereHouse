using App.Core.Attachments;
using App.Core.Exceptions;
using App.Core.Storage;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class AttachmentService(
    AppDbContext dbContext,
    IFileStorageService fileStorageService,
    IImageProcessingService? imageProcessingService = null
) : IAttachmentService
{
    private const long MaxAllowedFileSizeBytes = 50L * 1024L * 1024L; // 50 MB

    public async Task<IReadOnlyList<ItemAttachmentDto>?> GetAttachmentsAsync(
        Guid userId,
        Guid itemId,
        CancellationToken cancellationToken = default
    )
    {
        var item = await VerifyItemAccessAsync(userId, itemId, cancellationToken);
        if (item is null)
        {
            return null;
        }

        var attachments = await dbContext
            .ItemAttachments.AsNoTracking()
            .Where(a => a.ItemId == itemId)
            .OrderByDescending(a => a.IsPrimaryPhoto)
            .ThenByDescending(a => a.CreatedAt)
            .ToListAsync(cancellationToken);

        return attachments.Select(MapToDto).ToList();
    }

    public async Task<ItemAttachmentDto?> UploadAttachmentAsync(
        Guid userId,
        Guid itemId,
        Stream fileStream,
        string originalFileName,
        string contentType,
        long fileSizeBytes,
        UploadItemAttachmentRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(fileStream);
        ArgumentNullException.ThrowIfNull(request);

        if (fileSizeBytes <= 0 || fileSizeBytes > MaxAllowedFileSizeBytes)
        {
            throw new ArgumentException(
                $"File size must be between 1 byte and {MaxAllowedFileSizeBytes / (1024 * 1024)} MB.",
                nameof(fileSizeBytes)
            );
        }

        var item = await VerifyItemAccessAsync(userId, itemId, cancellationToken);
        if (item is null)
        {
            return null;
        }

        using var memoryStream = new MemoryStream();
        await fileStream.CopyToAsync(memoryStream, cancellationToken);
        var fileBytes = memoryStream.ToArray();
        memoryStream.Position = 0;

        var stored = await fileStorageService.SaveFileAsync(
            memoryStream,
            originalFileName,
            cancellationToken
        );

        string? thumbnailRelativePath = null;
        string? thumbnailContentType = null;
        if (imageProcessingService is not null && request.AttachmentType == AttachmentType.Photo)
        {
            var thumb = await imageProcessingService.TryGenerateThumbnailAsync(
                fileBytes,
                contentType,
                cancellationToken: cancellationToken
            );
            if (thumb is not null)
            {
                await using var thumbStream = new MemoryStream(thumb.Bytes);
                var thumbBaseName = Path.GetFileNameWithoutExtension(originalFileName);
                var storedThumb = await fileStorageService.SaveFileAsync(
                    thumbStream,
                    $"{thumbBaseName}_thumb{thumb.FileExtension}",
                    cancellationToken
                );
                thumbnailRelativePath = storedThumb.StorageRelativePath;
                thumbnailContentType = thumb.ContentType;
            }
        }

        string? extractedText = null;
        if (!string.IsNullOrWhiteSpace(request.ExtractedTextOverride))
        {
            extractedText = request.ExtractedTextOverride.Trim();
        }
        else
        {
            extractedText = PdfTextExtractor.ExtractText(fileBytes, contentType, originalFileName);
        }

        var existingAttachments = await dbContext
            .ItemAttachments.Where(a => a.ItemId == itemId)
            .ToListAsync(cancellationToken);

        var shouldBePrimary =
            request.IsPrimaryPhoto
            || (
                request.AttachmentType == AttachmentType.Photo
                && !existingAttachments.Any(a => a.IsPrimaryPhoto)
            );

        if (shouldBePrimary && existingAttachments.Count > 0)
        {
            foreach (var existing in existingAttachments.Where(a => a.IsPrimaryPhoto))
            {
                existing.IsPrimaryPhoto = false;
            }
        }

        var attachment = new ItemAttachment
        {
            ItemId = itemId,
            AttachmentType = request.AttachmentType,
            FileName = stored.SanitizedFileName,
            ContentType = string.IsNullOrWhiteSpace(contentType)
                ? "application/octet-stream"
                : contentType.Trim(),
            FileSizeBytes = stored.FileSizeBytes,
            StorageRelativePath = stored.StorageRelativePath,
            ThumbnailRelativePath = thumbnailRelativePath,
            ThumbnailContentType = thumbnailContentType,
            Notes = request.Notes?.Trim(),
            ExtractedText = extractedText,
            IsPrimaryPhoto = shouldBePrimary,
            UploadedByUserId = userId,
        };

        dbContext.ItemAttachments.Add(attachment);
        item.LastTouchedAt = DateTimeOffset.UtcNow;

        await dbContext.SaveChangesAsync(cancellationToken);

        return MapToDto(attachment);
    }

    public async Task<AttachmentContentResult?> OpenAttachmentContentAsync(
        Guid userId,
        Guid itemId,
        Guid attachmentId,
        bool thumbnail = false,
        CancellationToken cancellationToken = default
    )
    {
        var item = await VerifyItemAccessAsync(userId, itemId, cancellationToken);
        if (item is null)
        {
            return null;
        }

        var attachment = await dbContext
            .ItemAttachments.AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.Id == attachmentId && a.ItemId == itemId,
                cancellationToken
            );

        if (attachment is null)
        {
            return null;
        }

        if (thumbnail && !string.IsNullOrWhiteSpace(attachment.ThumbnailRelativePath))
        {
            var thumbStream = await fileStorageService.OpenReadAsync(
                attachment.ThumbnailRelativePath,
                cancellationToken
            );
            if (thumbStream is not null)
            {
                var thumbName = $"{Path.GetFileNameWithoutExtension(attachment.FileName)}.webp";
                return new AttachmentContentResult(
                    thumbStream,
                    thumbName,
                    attachment.ThumbnailContentType ?? "image/webp",
                    thumbStream.CanSeek ? thumbStream.Length : 0L
                );
            }
        }

        var stream = await fileStorageService.OpenReadAsync(
            attachment.StorageRelativePath,
            cancellationToken
        );
        if (stream is null)
        {
            return null;
        }

        return new AttachmentContentResult(
            stream,
            attachment.FileName,
            attachment.ContentType,
            attachment.FileSizeBytes
        );
    }

    public async Task<ItemAttachmentDto?> UpdateAttachmentAsync(
        Guid userId,
        Guid itemId,
        Guid attachmentId,
        UpdateItemAttachmentRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var item = await VerifyItemAccessAsync(userId, itemId, cancellationToken);
        if (item is null)
        {
            return null;
        }

        var attachment = await dbContext.ItemAttachments.SingleOrDefaultAsync(
            a => a.Id == attachmentId && a.ItemId == itemId,
            cancellationToken
        );

        if (attachment is null)
        {
            return null;
        }

        if (request.IsPrimaryPhoto && !attachment.IsPrimaryPhoto)
        {
            var otherAttachments = await dbContext
                .ItemAttachments.Where(a => a.ItemId == itemId && a.Id != attachmentId)
                .ToListAsync(cancellationToken);

            foreach (var other in otherAttachments.Where(a => a.IsPrimaryPhoto))
            {
                other.IsPrimaryPhoto = false;
            }
        }

        attachment.AttachmentType = request.AttachmentType;
        attachment.Notes = request.Notes?.Trim();
        attachment.IsPrimaryPhoto = request.IsPrimaryPhoto;
        if (request.ExtractedTextOverride != null)
        {
            attachment.ExtractedText = string.IsNullOrWhiteSpace(request.ExtractedTextOverride)
                ? null
                : request.ExtractedTextOverride.Trim();
        }
        item.LastTouchedAt = DateTimeOffset.UtcNow;

        await dbContext.SaveChangesAsync(cancellationToken);

        return MapToDto(attachment);
    }

    public async Task<bool> DeleteAttachmentAsync(
        Guid userId,
        Guid itemId,
        Guid attachmentId,
        CancellationToken cancellationToken = default
    )
    {
        var item = await VerifyItemAccessAsync(userId, itemId, cancellationToken);
        if (item is null)
        {
            return false;
        }

        var attachment = await dbContext.ItemAttachments.SingleOrDefaultAsync(
            a => a.Id == attachmentId && a.ItemId == itemId,
            cancellationToken
        );

        if (attachment is null)
        {
            return false;
        }

        dbContext.ItemAttachments.Remove(attachment);
        item.LastTouchedAt = DateTimeOffset.UtcNow;

        await dbContext.SaveChangesAsync(cancellationToken);

        await fileStorageService.DeleteFileAsync(attachment.StorageRelativePath, cancellationToken);
        if (!string.IsNullOrWhiteSpace(attachment.ThumbnailRelativePath))
        {
            await fileStorageService.DeleteFileAsync(
                attachment.ThumbnailRelativePath,
                cancellationToken
            );
        }

        return true;
    }

    private async Task<InventoryItem?> VerifyItemAccessAsync(
        Guid userId,
        Guid itemId,
        CancellationToken cancellationToken
    )
    {
        var item = await dbContext.InventoryItems.SingleOrDefaultAsync(
            i => i.Id == itemId,
            cancellationToken
        );

        if (item is null)
        {
            return null;
        }

        if (
            !ItemAccessHelper.IsItemDirectlyAccessible(
                item.IsPrivate,
                item.OwnerId,
                item.SharedWithUserIdsJson,
                userId
            )
        )
        {
            throw new ForbiddenException(
                "You do not have permission to access attachments for this private item."
            );
        }

        if (item.HomeLocationId.HasValue)
        {
            var allLocations = await dbContext
                .LocationNodes.AsNoTracking()
                .ToDictionaryAsync(n => n.Id, cancellationToken);

            if (
                !ItemAccessHelper.VerifyLocationChainAccessible(
                    item.HomeLocationId,
                    userId,
                    allLocations
                )
            )
            {
                throw new ForbiddenException(
                    "You do not have permission to access attachments for this item stored in a private location."
                );
            }
        }

        return item;
    }

    private static ItemAttachmentDto MapToDto(ItemAttachment a) =>
        new(
            a.Id,
            a.ItemId,
            a.AttachmentType,
            a.FileName,
            a.ContentType,
            a.FileSizeBytes,
            a.Notes,
            a.IsPrimaryPhoto,
            a.UploadedByUserId,
            a.CreatedAt,
            a.ModifiedAt,
            !string.IsNullOrWhiteSpace(a.ExtractedText),
            a.ExtractedText
        );
}
