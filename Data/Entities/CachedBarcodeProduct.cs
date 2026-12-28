using App.Core.Items;

namespace App.Data.Entities;

public sealed class CachedBarcodeProduct : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string NormalizedBarcode { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Brand { get; set; }

    public string? ModelNumber { get; set; }

    public string? Description { get; set; }

    public string? SuggestedCategoryName { get; set; }

    public ItemType SuggestedItemType { get; set; } = ItemType.Unique;

    public string? SuggestedUnit { get; set; }

    public string? ThumbnailUrl { get; set; }

    public DateTimeOffset CachedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
