using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using App.Core.Attachments;
using App.Core.Authentication;
using App.Core.Items;
using App.Core.Locations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

#pragma warning disable MSTEST0037

[TestClass]
public sealed class Phase14Wave2IntegrationTests
{
    // Valid 1x1 RGBA PNG
    private static readonly byte[] SamplePngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
    );

    private CustomWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new CustomWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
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
    public async Task ItemAttachment_PngUpload_ServesWebpThumbnailAndSafeInline_AndUnsafeInlineForcesAttachment()
    {
        await RegisterAndAuthenticateAsync(_client, "media_w2@example.com", "media_w2");

        var itemResp = await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest("Camera Lens 50mm", ItemType: ItemType.Unique)
        );
        Assert.AreEqual(HttpStatusCode.Created, itemResp.StatusCode);
        var item = await itemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(item);

        using var pngForm = new MultipartFormDataContent();
        var pngContent = new ByteArrayContent(SamplePngBytes);
        pngContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        pngForm.Add(pngContent, "file", "lens.png");
        pngForm.Add(new StringContent(((int)AttachmentType.Photo).ToString()), "attachmentType");
        pngForm.Add(new StringContent("true"), "isPrimaryPhoto");

        var uploadResp = await _client.PostAsync($"/api/items/{item.Id}/attachments", pngForm);
        Assert.AreEqual(HttpStatusCode.Created, uploadResp.StatusCode);
        var attachment = await uploadResp.Content.ReadFromJsonAsync<ItemAttachmentDto>();
        Assert.IsNotNull(attachment);

        // 1. ?thumbnail=true returns WebP with private cache headers and nosniff
        var thumbResp = await _client.GetAsync(
            $"/api/items/{item.Id}/attachments/{attachment.Id}/content?thumbnail=true"
        );
        Assert.AreEqual(HttpStatusCode.OK, thumbResp.StatusCode);
        Assert.AreEqual("image/webp", thumbResp.Content.Headers.ContentType?.MediaType);
        Assert.IsTrue(
            thumbResp.Headers.TryGetValues("X-Content-Type-Options", out var nosniffVals)
                && nosniffVals.Contains("nosniff")
        );
        Assert.IsNotNull(thumbResp.Headers.CacheControl);
        Assert.IsTrue(thumbResp.Headers.CacheControl.Private);
        Assert.AreEqual(TimeSpan.FromSeconds(86400), thumbResp.Headers.CacheControl.MaxAge);

        var thumbBytes = await thumbResp.Content.ReadAsByteArrayAsync();
        Assert.IsGreaterThan(12, thumbBytes.Length);
        Assert.AreEqual("RIFF", Encoding.ASCII.GetString(thumbBytes, 0, 4));
        Assert.AreEqual("WEBP", Encoding.ASCII.GetString(thumbBytes, 8, 4));

        // 2. ?inline=true on safe PNG returns inline (no attachment disposition)
        var inlineResp = await _client.GetAsync(
            $"/api/items/{item.Id}/attachments/{attachment.Id}/content?inline=true"
        );
        Assert.AreEqual(HttpStatusCode.OK, inlineResp.StatusCode);
        Assert.AreEqual("image/png", inlineResp.Content.Headers.ContentType?.MediaType);
        Assert.IsNull(inlineResp.Content.Headers.ContentDisposition);

        // 3. Upload SVG and verify ?inline=true still forces Content-Disposition: attachment
        using var svgForm = new MultipartFormDataContent();
        var svgContent = new ByteArrayContent(
            Encoding.UTF8.GetBytes(
                "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>1</script></svg>"
            )
        );
        svgContent.Headers.ContentType = new MediaTypeHeaderValue("image/svg+xml");
        svgForm.Add(svgContent, "file", "diagram.svg");
        svgForm.Add(new StringContent(((int)AttachmentType.Other).ToString()), "attachmentType");

        var svgUploadResp = await _client.PostAsync($"/api/items/{item.Id}/attachments", svgForm);
        Assert.AreEqual(HttpStatusCode.Created, svgUploadResp.StatusCode);
        var svgAtt = await svgUploadResp.Content.ReadFromJsonAsync<ItemAttachmentDto>();
        Assert.IsNotNull(svgAtt);

        var svgInlineAttempt = await _client.GetAsync(
            $"/api/items/{item.Id}/attachments/{svgAtt.Id}/content?inline=true"
        );
        Assert.AreEqual(HttpStatusCode.OK, svgInlineAttempt.StatusCode);
        Assert.IsNotNull(svgInlineAttempt.Content.Headers.ContentDisposition);
        Assert.AreEqual(
            "attachment",
            svgInlineAttempt.Content.Headers.ContentDisposition.DispositionType
        );

        // 4. Delete attachment and confirm thumbnail 404
        var delResp = await _client.DeleteAsync(
            $"/api/items/{item.Id}/attachments/{attachment.Id}"
        );
        Assert.AreEqual(HttpStatusCode.NoContent, delResp.StatusCode);

        var goneResp = await _client.GetAsync(
            $"/api/items/{item.Id}/attachments/{attachment.Id}/content?thumbnail=true"
        );
        Assert.AreEqual(HttpStatusCode.NotFound, goneResp.StatusCode);
    }

    [TestMethod]
    public async Task LocationCoverPhoto_PngUpload_ServesWebpThumbnailAndCleansUpOnDelete()
    {
        await RegisterAndAuthenticateAsync(_client, "cover_w2@example.com", "cover_w2");

        var locResp = await _client.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest("Tool Shed", LocationNodeType.FixedLocation)
        );
        Assert.AreEqual(HttpStatusCode.Created, locResp.StatusCode);
        var loc = await locResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(loc);

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(SamplePngBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "file", "shed-cover.png");

        var uploadResp = await _client.PostAsync($"/api/locations/{loc.Id}/cover-photo", form);
        Assert.AreEqual(HttpStatusCode.OK, uploadResp.StatusCode);

        var thumbResp = await _client.GetAsync(
            $"/api/locations/{loc.Id}/cover-photo?thumbnail=true"
        );
        Assert.AreEqual(HttpStatusCode.OK, thumbResp.StatusCode);
        Assert.AreEqual("image/webp", thumbResp.Content.Headers.ContentType?.MediaType);
        var bytes = await thumbResp.Content.ReadAsByteArrayAsync();
        Assert.AreEqual("WEBP", Encoding.ASCII.GetString(bytes, 8, 4));

        var delResp = await _client.DeleteAsync($"/api/locations/{loc.Id}/cover-photo");
        Assert.AreEqual(HttpStatusCode.OK, delResp.StatusCode);

        var afterDelResp = await _client.GetAsync(
            $"/api/locations/{loc.Id}/cover-photo?thumbnail=true"
        );
        Assert.AreEqual(HttpStatusCode.NotFound, afterDelResp.StatusCode);
    }
}
