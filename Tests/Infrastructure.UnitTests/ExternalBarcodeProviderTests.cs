using System.Net;
using System.Text;
using App.Infrastructure.Intake;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.UnitTests;

#pragma warning disable MSTEST0037

[TestClass]
public sealed class ExternalBarcodeProviderTests
{
    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responder
    ) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => Task.FromResult(responder(request));
    }

    [TestMethod]
    public async Task LookupAsync_OpenLibraryIsbn_ParsesBookMetadataAndCoverUrl()
    {
        var json = """
            {
              "ISBN:9780134685991": {
                "title": "Effective Java",
                "publishers": [{ "name": "Addison-Wesley" }],
                "cover": { "medium": "https://covers.openlibrary.org/b/id/8231996-M.jpg" }
              }
            }
            """;

        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(
            HttpStatusCode.OK
        )
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });
        using var http = new HttpClient(handler);
        var provider = new ExternalBarcodeProvider(
            http,
            Options.Create(new BarcodeLookupOptions { EnableExternalLookup = true })
        );

        var hit = await provider.LookupAsync("9780134685991");

        Assert.IsNotNull(hit);
        Assert.IsTrue(hit.Found);
        Assert.AreEqual("OpenLibrary", hit.Source);
        Assert.AreEqual("Effective Java", hit.Name);
        Assert.AreEqual("Addison-Wesley", hit.Brand);
        Assert.AreEqual("Books & Media", hit.SuggestedCategoryName);
        Assert.AreEqual("https://covers.openlibrary.org/b/id/8231996-M.jpg", hit.ThumbnailUrl);
    }

    [TestMethod]
    public async Task LookupAsync_OpenFoodFactsGtin_FallsBackCleanlyAcrossProviders()
    {
        var offJson = """
            {
              "status": 1,
              "product": {
                "product_name": "Sparkling Mineral Water",
                "brands": "San Pellegrino, Nestle",
                "quantity": "750 ml",
                "image_front_small_url": "https://images.openfoodfacts.org/example.jpg"
              }
            }
            """;

        using var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.Host.Contains("openfoodfacts"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(offJson, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var provider = new ExternalBarcodeProvider(
            http,
            Options.Create(new BarcodeLookupOptions { EnableExternalLookup = true })
        );

        var hit = await provider.LookupAsync("0041508800051");

        Assert.IsNotNull(hit);
        Assert.AreEqual("OpenFoodFacts", hit.Source);
        Assert.AreEqual("Sparkling Mineral Water", hit.Name);
        Assert.AreEqual("San Pellegrino", hit.Brand);
        Assert.AreEqual("https://images.openfoodfacts.org/example.jpg", hit.ThumbnailUrl);
    }

    [TestMethod]
    public async Task LookupAsync_WhenDisabled_ReturnsNullWithoutNetwork()
    {
        using var handler = new StubHttpMessageHandler(_ =>
            throw new InvalidOperationException("Network should not be called")
        );
        using var http = new HttpClient(handler);
        var provider = new ExternalBarcodeProvider(
            http,
            Options.Create(new BarcodeLookupOptions { EnableExternalLookup = false })
        );

        var hit = await provider.LookupAsync("9780134685991");
        Assert.IsNull(hit);
    }
}
