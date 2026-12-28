using App.Core.Items;

namespace App.Core.Intake;

public sealed record ExternalBarcodeLookupResult(
    bool Found,
    string Source,
    string? Name = null,
    string? Brand = null,
    string? ModelNumber = null,
    string? Description = null,
    string? SuggestedCategoryName = null,
    ItemType SuggestedItemType = ItemType.Unique,
    string? SuggestedUnit = null,
    string? ThumbnailUrl = null
);

public interface IExternalBarcodeProvider
{
    Task<ExternalBarcodeLookupResult?> LookupAsync(
        string normalizedBarcode,
        CancellationToken cancellationToken = default
    );
}
