using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using App.Core.Intake;
using App.Core.Network;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.Intake;

public sealed class AiVisionOptions
{
    public const string SectionName = "AiVision";

    public string Provider { get; set; } = "Disabled"; // Disabled | OpenAiCompatible | Gemini | Mock
    public string Endpoint { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gpt-4o-mini";
    public int TimeoutSeconds { get; set; } = 30;
    public long MaxImageBytes { get; set; } = 8L * 1024L * 1024L;
}

public sealed class VisionIntakeService(HttpClient httpClient, IOptions<AiVisionOptions> options)
    : IVisionIntakeService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly AiVisionOptions _options = options.Value;

    public VisionStatusDto GetStatus()
    {
        var provider = (_options.Provider ?? "Disabled").Trim();
        if (provider.Equals("Mock", StringComparison.OrdinalIgnoreCase))
        {
            return new VisionStatusDto(true, "Mock", "mock-vision-v1", "Mock AI Vision active.");
        }

        if (provider.Equals("OpenAiCompatible", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(_options.Endpoint))
            {
                return new VisionStatusDto(
                    false,
                    provider,
                    _options.Model,
                    "AiVision:Endpoint is not configured."
                );
            }

            return new VisionStatusDto(
                true,
                provider,
                _options.Model,
                "OpenAI-compatible vision ready."
            );
        }

        if (provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(_options.ApiKey))
            {
                return new VisionStatusDto(
                    false,
                    provider,
                    _options.Model,
                    "AiVision:ApiKey is not configured."
                );
            }

            return new VisionStatusDto(true, provider, _options.Model, "Gemini Vision ready.");
        }

        return new VisionStatusDto(
            false,
            "Disabled",
            null,
            "Configure AiVision:Provider (OpenAiCompatible for Ollama/OpenAI, or Gemini) in appsettings/environment to enable AI photo parsing."
        );
    }

    public async Task<VisionScanResponseDto> AnalyzeImageAsync(
        ReadOnlyMemory<byte> imageBytes,
        string contentType,
        VisionScanMode mode,
        CancellationToken cancellationToken = default
    )
    {
        var status = GetStatus();
        if (!status.Enabled)
        {
            return new VisionScanResponseDto(false, status.Provider, mode, [], status.Message);
        }

        if (imageBytes.IsEmpty || imageBytes.Length > _options.MaxImageBytes)
        {
            return new VisionScanResponseDto(
                false,
                status.Provider,
                mode,
                [],
                $"Image must be non-empty and <= {_options.MaxImageBytes / (1024 * 1024)} MB."
            );
        }

        if (status.Provider.Equals("Mock", StringComparison.OrdinalIgnoreCase))
        {
            return BuildMockResponse(mode);
        }

        var prompt = BuildPrompt(mode);
        var mimeType = string.IsNullOrWhiteSpace(contentType) ? "image/jpeg" : contentType;
        var base64 = Convert.ToBase64String(imageBytes.Span);
        var timeoutSec = Math.Clamp(_options.TimeoutSeconds, 5, 120);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));

        if (status.Provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            return await CallGeminiAsync(base64, mimeType, prompt, mode, cts.Token);
        }

        return await CallOpenAiCompatibleAsync(base64, mimeType, prompt, mode, cts.Token);
    }

    private async Task<VisionScanResponseDto> CallOpenAiCompatibleAsync(
        string base64,
        string mimeType,
        string prompt,
        VisionScanMode mode,
        CancellationToken ct
    )
    {
        var rawEndpoint = _options.Endpoint.Trim().TrimEnd('/');
        var url = rawEndpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? rawEndpoint
            : $"{rawEndpoint}/v1/chat/completions";

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return new VisionScanResponseDto(
                false,
                _options.Provider,
                mode,
                [],
                "Invalid AiVision:Endpoint URL."
            );
        }

        var guardError = await OutboundNetworkGuard.ValidateOutboundUriAsync(
            uri,
            requireHttps: false,
            allowPrivateNetwork: true,
            ct
        );
        if (guardError is not null)
        {
            return new VisionScanResponseDto(false, _options.Provider, mode, [], guardError);
        }

        var body = new
        {
            model = _options.Model,
            temperature = 0.1,
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = prompt },
                        new
                        {
                            type = "image_url",
                            image_url = new { url = $"data:{mimeType};base64,{base64}" },
                        },
                    },
                },
            },
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body),
                Encoding.UTF8,
                "application/json"
            ),
        };
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                _options.ApiKey.Trim()
            );
        }

        using var resp = await httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new VisionScanResponseDto(
                false,
                _options.Provider,
                mode,
                [],
                $"Vision provider returned HTTP {(int)resp.StatusCode}."
            );
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var content = doc
            .RootElement.GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();

        var parsedItems = ParseDetectedItems(content);
        return new VisionScanResponseDto(true, _options.Provider, mode, parsedItems);
    }

    private async Task<VisionScanResponseDto> CallGeminiAsync(
        string base64,
        string mimeType,
        string prompt,
        VisionScanMode mode,
        CancellationToken ct
    )
    {
        var model = string.IsNullOrWhiteSpace(_options.Model)
            ? "gemini-2.5-flash"
            : _options.Model.Trim();
        var baseUrl = string.IsNullOrWhiteSpace(_options.Endpoint)
            ? "https://generativelanguage.googleapis.com"
            : _options.Endpoint.Trim().TrimEnd('/');
        var url = $"{baseUrl}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return new VisionScanResponseDto(false, "Gemini", mode, [], "Invalid Gemini endpoint.");
        }

        var guardError = await OutboundNetworkGuard.ValidateOutboundUriAsync(
            uri,
            requireHttps: true,
            allowPrivateNetwork: false,
            ct
        );
        if (guardError is not null)
        {
            return new VisionScanResponseDto(false, "Gemini", mode, [], guardError);
        }

        var body = new
        {
            contents = new[]
            {
                new
                {
                    parts = new object[]
                    {
                        new { text = prompt },
                        new { inline_data = new { mime_type = mimeType, data = base64 } },
                    },
                },
            },
            generationConfig = new { responseMimeType = "application/json", temperature = 0.1 },
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body),
                Encoding.UTF8,
                "application/json"
            ),
        };
        req.Headers.TryAddWithoutValidation("x-goog-api-key", _options.ApiKey.Trim());

        using var resp = await httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new VisionScanResponseDto(
                false,
                "Gemini",
                mode,
                [],
                $"Gemini API returned HTTP {(int)resp.StatusCode}."
            );
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var text = doc
            .RootElement.GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString();

        var parsedItems = ParseDetectedItems(text);
        return new VisionScanResponseDto(true, "Gemini", mode, parsedItems);
    }

    private static IReadOnlyList<VisionDetectedItemDto> ParseDetectedItems(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return [];
        }

        var cleaned = rawJson.Trim();
        if (cleaned.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = cleaned.IndexOf('\n');
            if (firstNewline >= 0)
            {
                cleaned = cleaned[(firstNewline + 1)..];
            }
            if (cleaned.EndsWith("```", StringComparison.Ordinal))
            {
                cleaned = cleaned[..^3];
            }
            cleaned = cleaned.Trim();
        }

        try
        {
            using var doc = JsonDocument.Parse(cleaned);
            JsonElement arrayEl;
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                arrayEl = doc.RootElement;
            }
            else if (
                doc.RootElement.TryGetProperty("items", out var itemsProp)
                && itemsProp.ValueKind == JsonValueKind.Array
            )
            {
                arrayEl = itemsProp;
            }
            else
            {
                return [];
            }

            var results = new List<VisionDetectedItemDto>();
            foreach (var itemEl in arrayEl.EnumerateArray())
            {
                var dto = JsonSerializer.Deserialize<VisionDetectedItemDto>(
                    itemEl.GetRawText(),
                    JsonOptions
                );
                if (dto is not null && !string.IsNullOrWhiteSpace(dto.Name))
                {
                    results.Add(dto);
                }
            }

            return results;
        }
        catch
        {
            return [];
        }
    }

    private static string BuildPrompt(VisionScanMode mode) =>
        mode switch
        {
            VisionScanMode.ReceiptScan =>
                "Extract purchased inventory items, retailer, purchasePrice (decimal), purchaseDate (ISO-8601), brand, and modelNumber from this receipt image. Return strictly JSON object { \"items\": [ { \"name\": string, \"suggestedQuantity\": number, \"unit\": string|null, \"brand\": string|null, \"modelNumber\": string|null, \"serialNumber\": null, \"barcodeNumber\": null, \"suggestedCategory\": string|null, \"description\": string|null, \"retailer\": string|null, \"purchaseDate\": string|null, \"purchasePrice\": number|null, \"confidence\": number } ] }.",
            VisionScanMode.NameplateScan =>
                "Read the appliance/tool serial plate or label in this photo. Extract product name, brand, modelNumber, serialNumber, barcodeNumber, and suggestedCategory. Return strictly JSON { \"items\": [ { \"name\": string, \"suggestedQuantity\": 1, \"unit\": null, \"brand\": string|null, \"modelNumber\": string|null, \"serialNumber\": string|null, \"barcodeNumber\": string|null, \"suggestedCategory\": string|null, \"description\": string|null, \"retailer\": null, \"purchaseDate\": null, \"purchasePrice\": null, \"confidence\": number } ] }.",
            _ =>
                "Catalog every distinct physical tool, part, or household item visible in this storage bin/shelf photo. Return strictly JSON object { \"items\": [ { \"name\": string, \"suggestedQuantity\": number, \"unit\": string|null, \"brand\": string|null, \"modelNumber\": string|null, \"serialNumber\": null, \"barcodeNumber\": null, \"suggestedCategory\": string|null, \"description\": string|null, \"retailer\": null, \"purchaseDate\": null, \"purchasePrice\": null, \"confidence\": number } ] }.",
        };

    private static VisionScanResponseDto BuildMockResponse(VisionScanMode mode) =>
        mode switch
        {
            VisionScanMode.ReceiptScan => new VisionScanResponseDto(
                true,
                "Mock",
                mode,
                [
                    new VisionDetectedItemDto(
                        Name: "DeWalt 20V MAX 5.0Ah Battery 2-Pack",
                        SuggestedQuantity: 1m,
                        Unit: "pack",
                        Brand: "DeWalt",
                        ModelNumber: "DCB205-2",
                        SuggestedCategory: "Batteries & Power",
                        Retailer: "Home Depot",
                        PurchaseDate: DateTimeOffset.UtcNow.Date,
                        PurchasePrice: 149.00m,
                        Confidence: 0.96
                    ),
                ]
            ),
            VisionScanMode.NameplateScan => new VisionScanResponseDto(
                true,
                "Mock",
                mode,
                [
                    new VisionDetectedItemDto(
                        Name: "Makita Random Orbit Sander",
                        SuggestedQuantity: 1m,
                        Brand: "Makita",
                        ModelNumber: "BO5041",
                        SerialNumber: "MK-88342019",
                        SuggestedCategory: "Power Tools",
                        Confidence: 0.95
                    ),
                ]
            ),
            _ => new VisionScanResponseDto(
                true,
                "Mock",
                mode,
                [
                    new VisionDetectedItemDto(
                        Name: "Wera Hex-Plus Metric Allen Key Set",
                        SuggestedQuantity: 1m,
                        Unit: "set",
                        Brand: "Wera",
                        ModelNumber: "950/9",
                        SuggestedCategory: "Hand Tools",
                        Confidence: 0.94
                    ),
                    new VisionDetectedItemDto(
                        Name: "M5 x 16mm Stainless Socket Cap Screws",
                        SuggestedQuantity: 25m,
                        Unit: "pcs",
                        SuggestedCategory: "Hardware & Consumables",
                        Confidence: 0.89
                    ),
                ]
            ),
        };
}
