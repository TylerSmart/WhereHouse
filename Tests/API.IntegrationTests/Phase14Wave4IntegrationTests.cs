using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.Intake;
using App.Core.Items;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

#pragma warning disable MSTEST0037

[TestClass]
public sealed class Phase14Wave4IntegrationTests
{
    private sealed class CountingFakeExternalBarcodeProvider : IExternalBarcodeProvider
    {
        public int CallCount { get; private set; }

        public Task<ExternalBarcodeLookupResult?> LookupAsync(
            string normalizedBarcode,
            CancellationToken cancellationToken = default
        )
        {
            CallCount++;
            if (normalizedBarcode == "012345678905")
            {
                return Task.FromResult<ExternalBarcodeLookupResult?>(
                    new ExternalBarcodeLookupResult(
                        Found: true,
                        Source: "OpenProductsFacts",
                        Name: "Heavy Duty Utility Knife",
                        Brand: "Stanley",
                        ModelNumber: "10-099",
                        SuggestedCategoryName: "Hand Tools",
                        SuggestedItemType: ItemType.Unique,
                        ThumbnailUrl: "https://images.example.invalid/knife.png"
                    )
                );
            }

            return Task.FromResult<ExternalBarcodeLookupResult?>(null);
        }
    }

    private static async Task<AuthResponse> RegisterAndAuthenticateAsync(
        HttpClient client,
        string email,
        string username
    )
    {
        var register = new RegisterRequest(email, username, "Password123!");
        var response = await client.PostAsJsonAsync("/api/auth/register", register);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    [TestMethod]
    public async Task ExternalBarcodeLookup_CachesHitInDatabase_AndRapidIntakeRejectsSsrfThumbnailUrl()
    {
        var fakeProvider = new CountingFakeExternalBarcodeProvider();
        using var factory = new CustomWebApplicationFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IExternalBarcodeProvider>();
                services.AddSingleton<IExternalBarcodeProvider>(fakeProvider);
            });
        });
        using var client = factory.CreateClient();
        await RegisterAndAuthenticateAsync(client, "w4_bc@example.com", "w4_bc");

        // 1st lookup calls external provider and caches result
        var first = await client.GetFromJsonAsync<BarcodeProductLookupDto>(
            "/api/intake/barcode/012345678905"
        );
        Assert.IsNotNull(first);
        Assert.IsTrue(first.Found);
        Assert.AreEqual("OpenProductsFacts", first.Source);
        Assert.AreEqual("Heavy Duty Utility Knife", first.Name);
        Assert.AreEqual("https://images.example.invalid/knife.png", first.ThumbnailUrl);
        Assert.AreEqual(1, fakeProvider.CallCount);

        // 2nd lookup is served from CachedBarcodeProducts DB table without hitting external provider
        var second = await client.GetFromJsonAsync<BarcodeProductLookupDto>(
            "/api/intake/barcode/012345678905"
        );
        Assert.IsNotNull(second);
        Assert.IsTrue(second.Found);
        Assert.AreEqual("Cached:OpenProductsFacts", second.Source);
        Assert.AreEqual(1, fakeProvider.CallCount);

        // SSRF thumbnail rejection: private/metadata/non-HTTPS URLs rejected with 400 BadRequest
        var ssrfHttp = await client.PostAsJsonAsync(
            "/api/intake/rapid",
            new RapidIntakeItemRequest(
                Name: "Evil Thumbnail Item",
                ImportThumbnailUrl: "http://169.254.169.254/latest/meta-data/"
            )
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, ssrfHttp.StatusCode);

        var ssrfLoopback = await client.PostAsJsonAsync(
            "/api/intake/rapid",
            new RapidIntakeItemRequest(
                Name: "Evil Loopback Item",
                ImportThumbnailUrl: "https://127.0.0.1/secret.png"
            )
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, ssrfLoopback.StatusCode);
    }

    [TestMethod]
    public async Task VisionIntake_DefaultDisabled_AndMockModeParsesBinAndReceiptPhotos()
    {
        // Default disabled
        using (var defaultFactory = new CustomWebApplicationFactory())
        using (var defaultClient = defaultFactory.CreateClient())
        {
            await RegisterAndAuthenticateAsync(defaultClient, "w4_vis1@example.com", "w4_vis1");
            var status = await defaultClient.GetFromJsonAsync<VisionStatusDto>(
                "/api/intake/vision/status"
            );
            Assert.IsNotNull(status);
            Assert.IsFalse(status.Enabled);
        }

        // Mock mode enabled
        using var mockFactory = new CustomWebApplicationFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("AiVision:Provider", "Mock");
        });
        using var client = mockFactory.CreateClient();
        await RegisterAndAuthenticateAsync(client, "w4_vis2@example.com", "w4_vis2");

        var statusOk = await client.GetFromJsonAsync<VisionStatusDto>("/api/intake/vision/status");
        Assert.IsNotNull(statusOk);
        Assert.IsTrue(statusOk.Enabled);
        Assert.AreEqual("Mock", statusOk.Provider);

        using var form1 = new MultipartFormDataContent();
        var bytes = new ByteArrayContent([1, 2, 3, 4]);
        bytes.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form1.Add(bytes, "file", "bin.jpg");

        var binResp = await client.PostAsync("/api/intake/vision/bin-scan", form1);
        Assert.AreEqual(HttpStatusCode.OK, binResp.StatusCode);
        var binDto = await binResp.Content.ReadFromJsonAsync<VisionScanResponseDto>();
        Assert.IsNotNull(binDto);
        Assert.IsTrue(binDto.Enabled);
        Assert.IsGreaterThanOrEqualTo(2, binDto.Items.Count);

        using var form2 = new MultipartFormDataContent();
        var bytes2 = new ByteArrayContent([5, 6, 7, 8]);
        bytes2.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form2.Add(bytes2, "file", "plate.png");

        var plateResp = await client.PostAsync(
            "/api/intake/vision/receipt-scan?nameplate=true",
            form2
        );
        Assert.AreEqual(HttpStatusCode.OK, plateResp.StatusCode);
        var plateDto = await plateResp.Content.ReadFromJsonAsync<VisionScanResponseDto>();
        Assert.IsNotNull(plateDto);
        Assert.HasCount(1, plateDto.Items);
        Assert.AreEqual("MK-88342019", plateDto.Items[0].SerialNumber);
    }
}
