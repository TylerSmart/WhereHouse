using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Core.Intake;
using App.Core.Items;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.Intake;

public sealed class BarcodeLookupOptions
{
    public const string SectionName = "BarcodeLookup";

    public bool EnableExternalLookup { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 6;
    public string UserAgent { get; set; } = "WhereHouse/1.0 (+https://github.com/wherehouse)";
}

public sealed partial class ExternalBarcodeProvider(
    HttpClient httpClient,
    IOptions<BarcodeLookupOptions> options
) : IExternalBarcodeProvider
{
    private readonly BarcodeLookupOptions _options = options.Value;

    [GeneratedRegex(@"^\d{9}[\dX]$")]
    private static partial Regex Isbn10Pattern();

    public async Task<ExternalBarcodeLookupResult?> LookupAsync(
        string normalizedBarcode,
        CancellationToken cancellationToken = default
    )
    {
        if (!_options.EnableExternalLookup || string.IsNullOrWhiteSpace(normalizedBarcode))
        {
            return null;
        }

        var timeoutSec = Math.Clamp(_options.TimeoutSeconds, 1, 20);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        var ct = timeoutCts.Token;

        if (IsIsbn(normalizedBarcode))
        {
            var book = await TryLookupOpenLibraryAsync(normalizedBarcode, ct);
            if (book is not null)
            {
                return book;
            }
        }

        if (!BarcodeFormatHelper.IsStandardRetailBarcode(normalizedBarcode))
        {
            return null;
        }

        var opf = await TryLookupOpenFactsAsync(
            normalizedBarcode,
            $"https://world.openproductsfacts.org/api/v2/product/{Uri.EscapeDataString(normalizedBarcode)}.json",
            "OpenProductsFacts",
            "Household & General",
            ItemType.Unique,
            null,
            ct
        );
        if (opf is not null)
        {
            return opf;
        }

        var off = await TryLookupOpenFactsAsync(
            normalizedBarcode,
            $"https://world.openfoodfacts.org/api/v2/product/{Uri.EscapeDataString(normalizedBarcode)}.json",
            "OpenFoodFacts",
            "Pantry & Consumables",
            ItemType.Quantity,
            "pcs",
            ct
        );
        if (off is not null)
        {
            return off;
        }

        return await TryLookupUpcItemDbAsync(normalizedBarcode, ct);
    }

    private static bool IsIsbn(string code)
    {
        if (code.Length == 10 && Isbn10Pattern().IsMatch(code))
        {
            return true;
        }

        return code.Length == 13
            && (
                code.StartsWith("978", StringComparison.Ordinal)
                || code.StartsWith("979", StringComparison.Ordinal)
            )
            && code.All(char.IsDigit);
    }

    private async Task<ExternalBarcodeLookupResult?> TryLookupOpenLibraryAsync(
        string isbn,
        CancellationToken ct
    )
    {
        try
        {
            var key = $"ISBN:{isbn}";
            using var req = CreateRequest(
                $"https://openlibrary.org/api/books?bibkeys={Uri.EscapeDataString(key)}&format=json&jscmd=data"
            );
            using var resp = await httpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty(key, out var book))
            {
                return null;
            }

            var title = GetOptionalString(book, "title");
            if (string.IsNullOrWhiteSpace(title))
            {
                return null;
            }

            string? publisher = null;
            if (
                book.TryGetProperty("publishers", out var publishers)
                && publishers.ValueKind == JsonValueKind.Array
                && publishers.GetArrayLength() > 0
            )
            {
                publisher = GetOptionalString(publishers[0], "name");
            }

            string? thumbUrl = null;
            if (
                book.TryGetProperty("cover", out var cover)
                && cover.ValueKind == JsonValueKind.Object
            )
            {
                thumbUrl =
                    GetOptionalString(cover, "medium")
                    ?? GetOptionalString(cover, "large")
                    ?? GetOptionalString(cover, "small");
            }

            return new ExternalBarcodeLookupResult(
                Found: true,
                Source: "OpenLibrary",
                Name: Truncate(title, 200),
                Brand: Truncate(publisher, 100),
                ModelNumber: isbn,
                Description: null,
                SuggestedCategoryName: "Books & Media",
                SuggestedItemType: ItemType.Unique,
                SuggestedUnit: null,
                ThumbnailUrl: SanitizeHttpsImageUrl(thumbUrl)
            );
        }
        catch
        {
            return null;
        }
    }

    private async Task<ExternalBarcodeLookupResult?> TryLookupOpenFactsAsync(
        string barcode,
        string url,
        string sourceName,
        string defaultCategory,
        ItemType defaultItemType,
        string? defaultUnit,
        CancellationToken ct
    )
    {
        try
        {
            using var req = CreateRequest(url);
            using var resp = await httpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (
                !doc.RootElement.TryGetProperty("status", out var statusEl)
                || statusEl.ValueKind != JsonValueKind.Number
                || statusEl.GetInt32() != 1
                || !doc.RootElement.TryGetProperty("product", out var product)
            )
            {
                return null;
            }

            var name =
                GetOptionalString(product, "product_name")
                ?? GetOptionalString(product, "product_name_en")
                ?? GetOptionalString(product, "generic_name");
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var brand = GetOptionalString(product, "brands");
            if (!string.IsNullOrWhiteSpace(brand) && brand.Contains(','))
            {
                brand = brand.Split(',', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
            }

            var thumbUrl =
                GetOptionalString(product, "image_front_small_url")
                ?? GetOptionalString(product, "image_front_url")
                ?? GetOptionalString(product, "image_url");

            var qtyText = GetOptionalString(product, "quantity");

            return new ExternalBarcodeLookupResult(
                Found: true,
                Source: sourceName,
                Name: Truncate(name, 200),
                Brand: Truncate(brand, 100),
                ModelNumber: barcode,
                Description: Truncate(qtyText, 500),
                SuggestedCategoryName: defaultCategory,
                SuggestedItemType: defaultItemType,
                SuggestedUnit: defaultUnit,
                ThumbnailUrl: SanitizeHttpsImageUrl(thumbUrl)
            );
        }
        catch
        {
            return null;
        }
    }

    private async Task<ExternalBarcodeLookupResult?> TryLookupUpcItemDbAsync(
        string barcode,
        CancellationToken ct
    )
    {
        try
        {
            var url =
                $"https://api.upcitemdb.com/prod/trial/lookup?upc={Uri.EscapeDataString(barcode)}";
            using var req = CreateRequest(url);
            using var resp = await httpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (
                !doc.RootElement.TryGetProperty("items", out var items)
                || items.ValueKind != JsonValueKind.Array
                || items.GetArrayLength() == 0
            )
            {
                return null;
            }

            var first = items[0];
            var title = GetOptionalString(first, "title");
            if (string.IsNullOrWhiteSpace(title))
            {
                return null;
            }

            string? thumbUrl = null;
            if (
                first.TryGetProperty("images", out var images)
                && images.ValueKind == JsonValueKind.Array
                && images.GetArrayLength() > 0
                && images[0].ValueKind == JsonValueKind.String
            )
            {
                thumbUrl = images[0].GetString();
            }

            return new ExternalBarcodeLookupResult(
                Found: true,
                Source: "UPCitemdb",
                Name: Truncate(title, 200),
                Brand: Truncate(GetOptionalString(first, "brand"), 100),
                ModelNumber: Truncate(GetOptionalString(first, "model"), 100),
                Description: Truncate(GetOptionalString(first, "description"), 500),
                SuggestedCategoryName: Truncate(GetOptionalString(first, "category"), 100),
                SuggestedItemType: ItemType.Unique,
                SuggestedUnit: null,
                ThumbnailUrl: SanitizeHttpsImageUrl(thumbUrl)
            );
        }
        catch
        {
            return null;
        }
    }

    private HttpRequestMessage CreateRequest(string url)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.Clear();
        if (!string.IsNullOrWhiteSpace(_options.UserAgent))
        {
            req.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
        }
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return req;
    }

    private static string? GetOptionalString(JsonElement obj, string propName)
    {
        if (obj.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            var str = prop.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(str) ? null : str;
        }

        return null;
    }

    private static string? SanitizeHttpsImageUrl(string? url)
    {
        if (
            !string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
        )
        {
            return uri.ToString();
        }

        return null;
    }

    private static string? Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen];
    }
}
