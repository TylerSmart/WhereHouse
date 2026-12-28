using App.Core.Intake;
using App.Core.Items;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class BarcodeLookupService(
    AppDbContext dbContext,
    IExternalBarcodeProvider? externalBarcodeProvider = null
) : IBarcodeLookupService
{
    private sealed record CuratedProduct(
        string Name,
        string Brand,
        string? ModelNumber,
        string? Description,
        string SuggestedCategoryName,
        ItemType SuggestedItemType,
        string? SuggestedUnit
    );

    private static readonly Dictionary<string, CuratedProduct> CuratedCatalog = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["0885911362757"] = new(
            "20V MAX XR Brushless 3-Speed Hammer Drill",
            "DeWalt",
            "DCD996B",
            "High performance 3-speed all-metal transmission hammer drill bare tool.",
            "Power Tools",
            ItemType.Unique,
            null
        ),
        ["885911362757"] = new(
            "20V MAX XR Brushless 3-Speed Hammer Drill",
            "DeWalt",
            "DCD996B",
            "High performance 3-speed all-metal transmission hammer drill bare tool.",
            "Power Tools",
            ItemType.Unique,
            null
        ),
        ["0045242507979"] = new(
            "M18 FUEL 1/4\" Hex Impact Driver",
            "Milwaukee",
            "2853-20",
            "Compact brushless impact driver delivering up to 2,000 in-lbs of torque.",
            "Power Tools",
            ItemType.Unique,
            null
        ),
        ["045242507979"] = new(
            "M18 FUEL 1/4\" Hex Impact Driver",
            "Milwaukee",
            "2853-20",
            "Compact brushless impact driver delivering up to 2,000 in-lbs of torque.",
            "Power Tools",
            ItemType.Unique,
            null
        ),
        ["0041333415017"] = new(
            "Coppertop AA Alkaline Batteries (20-Pack)",
            "Duracell",
            "MN1500",
            "Long lasting 1.5V alkaline AA bulk pack with POWER BOOST ingredients.",
            "Batteries & Power",
            ItemType.Quantity,
            "pcs"
        ),
        ["041333415017"] = new(
            "Coppertop AA Alkaline Batteries (20-Pack)",
            "Duracell",
            "MN1500",
            "Long lasting 1.5V alkaline AA bulk pack with POWER BOOST ingredients.",
            "Batteries & Power",
            ItemType.Quantity,
            "pcs"
        ),
        ["0039800011329"] = new(
            "MAX AAA Alkaline Batteries (16-Pack)",
            "Energizer",
            "E92",
            "Leak-resistant 1.5V AAA alkaline household battery multipack.",
            "Batteries & Power",
            ItemType.Quantity,
            "pcs"
        ),
        ["039800011329"] = new(
            "MAX AAA Alkaline Batteries (16-Pack)",
            "Energizer",
            "E92",
            "Leak-resistant 1.5V AAA alkaline household battery multipack.",
            "Batteries & Power",
            ItemType.Quantity,
            "pcs"
        ),
        ["0848061059113"] = new(
            "Powerline III USB-C to USB-C Cable 6ft (100W)",
            "Anker",
            "A8753",
            "Durable braided USB 2.0 fast charging cable supporting up to 100W PD.",
            "Cables & Adapters",
            ItemType.Quantity,
            "pcs"
        ),
        ["848061059113"] = new(
            "Powerline III USB-C to USB-C Cable 6ft (100W)",
            "Anker",
            "A8753",
            "Durable braided USB 2.0 fast charging cable supporting up to 100W PD.",
            "Cables & Adapters",
            ItemType.Quantity,
            "pcs"
        ),
        ["0079567101109"] = new(
            "Multi-Use Product Lubricant Spray with Smart Straw 12oz",
            "WD-40",
            "110108",
            "Penetrating oil, water displacer, and rust preventative aerosol spray.",
            "Hardware & Consumables",
            ItemType.Quantity,
            "cans"
        ),
        ["079567101109"] = new(
            "Multi-Use Product Lubricant Spray with Smart Straw 12oz",
            "WD-40",
            "110108",
            "Penetrating oil, water displacer, and rust preventative aerosol spray.",
            "Hardware & Consumables",
            ItemType.Quantity,
            "cans"
        ),
        ["0051131919655"] = new(
            "Command Large Picture Hanging Strips (4 Pairs)",
            "3M",
            "17206",
            "Damage-free wall hanging adhesive mounting strips for framed art.",
            "Hardware & Consumables",
            ItemType.Quantity,
            "pairs"
        ),
        ["051131919655"] = new(
            "Command Large Picture Hanging Strips (4 Pairs)",
            "3M",
            "17206",
            "Damage-free wall hanging adhesive mounting strips for framed art.",
            "Hardware & Consumables",
            ItemType.Quantity,
            "pairs"
        ),
        ["0052427000033"] = new(
            "Super Glue Gel 20g",
            "Gorilla",
            "7700104",
            "No-run cyanoacrylate gel formula for vertical and irregular surfaces.",
            "Hardware & Consumables",
            ItemType.Quantity,
            "bottles"
        ),
        ["052427000033"] = new(
            "Super Glue Gel 20g",
            "Gorilla",
            "7700104",
            "No-run cyanoacrylate gel formula for vertical and irregular surfaces.",
            "Hardware & Consumables",
            ItemType.Quantity,
            "bottles"
        ),
        ["0073149940285"] = new(
            "27-Gallon Tough Storage Tote with Lid (Black/Yellow)",
            "HDX",
            "206127",
            "Heavy-duty stackable polypropylene storage container with snap-fit lid.",
            "Storage & Organization",
            ItemType.Unique,
            null
        ),
        ["073149940285"] = new(
            "27-Gallon Tough Storage Tote with Lid (Black/Yellow)",
            "HDX",
            "206127",
            "Heavy-duty stackable polypropylene storage container with snap-fit lid.",
            "Storage & Organization",
            ItemType.Unique,
            null
        ),
        ["5056561803258"] = new(
            "Raspberry Pi 5 (8GB RAM)",
            "Raspberry Pi",
            "RPI5-8GB",
            "Quad-core Arm Cortex-A76 64-bit single-board computer.",
            "Electronics & Computing",
            ItemType.Unique,
            null
        ),
    };

    public async Task<BarcodeProductLookupDto> LookupBarcodeAsync(
        Guid userId,
        string rawBarcode,
        CancellationToken cancellationToken = default
    )
    {
        var normalized = BarcodeFormatHelper.NormalizeBarcode(rawBarcode);

        // Step 1: Check existing accessible inventory in household
        var allLocations = await dbContext
            .LocationNodes.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        var existingItems = await dbContext
            .InventoryItems.AsNoTracking()
            .Include(i => i.Category)
            .Where(i => i.BarcodeNumber == normalized)
            .ToListAsync(cancellationToken);

        var existingItem = existingItems.FirstOrDefault(i =>
            ItemAccessHelper.IsItemAccessible(i, userId, allLocations)
        );

        if (existingItem is not null)
        {
            return new BarcodeProductLookupDto(
                normalized,
                Found: true,
                Source: "HouseholdCatalog",
                Name: existingItem.Name,
                Brand: existingItem.Brand,
                ModelNumber: existingItem.ModelNumber,
                Description: existingItem.Description,
                SuggestedCategoryName: existingItem.Category?.Name,
                MatchedCategoryId: existingItem.CategoryId,
                SuggestedItemType: existingItem.ItemType,
                SuggestedUnit: existingItem.Unit,
                ExistingItemId: existingItem.Id,
                ExistingItemShortCode: existingItem.ShortCode
            );
        }

        // Step 2: Check cached external barcode lookups (30-day TTL)
        var utcNow = DateTimeOffset.UtcNow;
        var cached = await dbContext
            .CachedBarcodeProducts.AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.NormalizedBarcode == normalized && c.ExpiresAt > utcNow,
                cancellationToken
            );

        if (cached is not null)
        {
            var matchedCatId = await ResolveCategoryIdAsync(
                cached.SuggestedCategoryName,
                cancellationToken
            );

            return new BarcodeProductLookupDto(
                normalized,
                Found: true,
                Source: $"Cached:{cached.Source}",
                Name: cached.Name,
                Brand: cached.Brand,
                ModelNumber: cached.ModelNumber,
                Description: cached.Description,
                SuggestedCategoryName: cached.SuggestedCategoryName,
                MatchedCategoryId: matchedCatId,
                SuggestedItemType: cached.SuggestedItemType,
                SuggestedUnit: cached.SuggestedUnit,
                ThumbnailUrl: cached.ThumbnailUrl
            );
        }

        // Step 3: Check curated catalog
        if (CuratedCatalog.TryGetValue(normalized, out var curated))
        {
            var matchedCategoryId = await ResolveCategoryIdAsync(
                curated.SuggestedCategoryName,
                cancellationToken
            );

            return new BarcodeProductLookupDto(
                normalized,
                Found: true,
                Source: "CuratedCatalog",
                Name: curated.Name,
                Brand: curated.Brand,
                ModelNumber: curated.ModelNumber,
                Description: curated.Description,
                SuggestedCategoryName: curated.SuggestedCategoryName,
                MatchedCategoryId: matchedCategoryId,
                SuggestedItemType: curated.SuggestedItemType,
                SuggestedUnit: curated.SuggestedUnit
            );
        }

        // Step 4: Live external lookup (OpenLibrary / OpenProductsFacts / OpenFoodFacts / UPCitemdb)
        if (externalBarcodeProvider is not null)
        {
            var external = await externalBarcodeProvider.LookupAsync(normalized, cancellationToken);
            if (external is { Found: true } && !string.IsNullOrWhiteSpace(external.Name))
            {
                await UpsertCacheAsync(normalized, external, utcNow, cancellationToken);
                var matchedCategoryId = await ResolveCategoryIdAsync(
                    external.SuggestedCategoryName,
                    cancellationToken
                );

                return new BarcodeProductLookupDto(
                    normalized,
                    Found: true,
                    Source: external.Source,
                    Name: external.Name,
                    Brand: external.Brand,
                    ModelNumber: external.ModelNumber,
                    Description: external.Description,
                    SuggestedCategoryName: external.SuggestedCategoryName,
                    MatchedCategoryId: matchedCategoryId,
                    SuggestedItemType: external.SuggestedItemType,
                    SuggestedUnit: external.SuggestedUnit,
                    ThumbnailUrl: external.ThumbnailUrl
                );
            }
        }

        // Step 5: Not found
        return new BarcodeProductLookupDto(normalized, Found: false, Source: "NotFound");
    }

    private async Task<Guid?> ResolveCategoryIdAsync(
        string? categoryName,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(categoryName))
        {
            return null;
        }

        var cat = await dbContext
            .Categories.AsNoTracking()
            .FirstOrDefaultAsync(c => EF.Functions.Like(c.Name, categoryName), cancellationToken);
        return cat?.Id;
    }

    private async Task UpsertCacheAsync(
        string normalizedBarcode,
        ExternalBarcodeLookupResult result,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var existing = await dbContext.CachedBarcodeProducts.FirstOrDefaultAsync(
                c => c.NormalizedBarcode == normalizedBarcode,
                cancellationToken
            );

            if (existing is null)
            {
                dbContext.CachedBarcodeProducts.Add(
                    new CachedBarcodeProduct
                    {
                        NormalizedBarcode = normalizedBarcode,
                        Source = result.Source,
                        Name = result.Name ?? normalizedBarcode,
                        Brand = result.Brand,
                        ModelNumber = result.ModelNumber,
                        Description = result.Description,
                        SuggestedCategoryName = result.SuggestedCategoryName,
                        SuggestedItemType = result.SuggestedItemType,
                        SuggestedUnit = result.SuggestedUnit,
                        ThumbnailUrl = result.ThumbnailUrl,
                        CachedAt = utcNow,
                        ExpiresAt = utcNow.AddDays(30),
                    }
                );
            }
            else
            {
                existing.Source = result.Source;
                existing.Name = result.Name ?? existing.Name;
                existing.Brand = result.Brand;
                existing.ModelNumber = result.ModelNumber;
                existing.Description = result.Description;
                existing.SuggestedCategoryName = result.SuggestedCategoryName;
                existing.SuggestedItemType = result.SuggestedItemType;
                existing.SuggestedUnit = result.SuggestedUnit;
                existing.ThumbnailUrl = result.ThumbnailUrl;
                existing.CachedAt = utcNow;
                existing.ExpiresAt = utcNow.AddDays(30);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Non-fatal cache write failure (e.g. concurrent lookup race)
        }
    }
}
