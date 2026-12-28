using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using App.Core.Attachments;
using App.Core.Authentication;
using App.Core.Categories;
using App.Core.Checkouts;
using App.Core.Insurance;
using App.Core.Intake;
using App.Core.Items;
using App.Core.Lifecycle;
using App.Core.Loadouts;
using App.Core.Locations;
using App.Core.Maintenance;
using App.Core.Portability;
using App.Core.QrCodes;
using App.Core.Search;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

#pragma warning disable MSTEST0037

[TestClass]
public sealed class Phase14Wave1IntegrationTests
{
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
    public async Task SharedPrivateItem_AllowsSharedUserAcrossAttachmentsScanBarcodeAndCheckout_BlocksUnshared()
    {
        await RegisterAndAuthenticateAsync(_client, "owner_w1@example.com", "owner_w1");

        using var bobClient = _factory.CreateClient();
        var bob = await RegisterAndAuthenticateAsync(bobClient, "bob_w1@example.com", "bob_w1");

        using var charlieClient = _factory.CreateClient();
        await RegisterAndAuthenticateAsync(charlieClient, "charlie_w1@example.com", "charlie_w1");

        var itemRes = await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                Name: "Shared Secret Laser Level",
                ItemType: ItemType.Unique,
                BarcodeNumber: "777000111222",
                PurchasePrice: 250m,
                IsPrivate: true,
                SharedWithUserIds: [bob.Id]
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, itemRes.StatusCode);
        var item = await itemRes.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(item);

        // Upload attachment as owner
        using var form = new MultipartFormDataContent();
        var fileBytes = Encoding.UTF8.GetBytes("Calibration Certificate PDF");
        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(fileContent, "file", "calibration.txt");
        form.Add(new StringContent("1"), "attachmentType");
        var attRes = await _client.PostAsync($"/api/items/{item.Id}/attachments", form);
        Assert.AreEqual(HttpStatusCode.Created, attRes.StatusCode);
        var att = await attRes.Content.ReadFromJsonAsync<ItemAttachmentDto>();
        Assert.IsNotNull(att);

        // Bob (shared) can list and download attachments
        var bobListAtt = await bobClient.GetAsync($"/api/items/{item.Id}/attachments");
        Assert.AreEqual(HttpStatusCode.OK, bobListAtt.StatusCode);
        var bobDownloadAtt = await bobClient.GetAsync(
            $"/api/items/{item.Id}/attachments/{att.Id}/content"
        );
        Assert.AreEqual(HttpStatusCode.OK, bobDownloadAtt.StatusCode);

        // Charlie (unshared) gets 403 on attachments
        var charlieListAtt = await charlieClient.GetAsync($"/api/items/{item.Id}/attachments");
        Assert.AreEqual(HttpStatusCode.Forbidden, charlieListAtt.StatusCode);

        // Bob can scan item short code; Charlie gets PrivateRestricted
        var bobScan = await bobClient.GetFromJsonAsync<ScanResolutionDto>(
            $"/api/scan/{item.ShortCode}"
        );
        Assert.IsNotNull(bobScan);
        Assert.AreEqual(ScanResolutionType.Item, bobScan.ResolutionType);
        Assert.AreEqual(item.Id, bobScan.Item?.Id);

        var charlieScan = await charlieClient.GetFromJsonAsync<ScanResolutionDto>(
            $"/api/scan/{item.ShortCode}"
        );
        Assert.IsNotNull(charlieScan);
        Assert.AreEqual(ScanResolutionType.PrivateRestricted, charlieScan.ResolutionType);

        // Bob can lookup barcode; Charlie gets NotFound
        var bobBarcode = await bobClient.GetFromJsonAsync<BarcodeProductLookupDto>(
            "/api/intake/barcode/777000111222"
        );
        Assert.IsNotNull(bobBarcode);
        Assert.IsTrue(bobBarcode.Found);

        var charlieBarcode = await charlieClient.GetFromJsonAsync<BarcodeProductLookupDto>(
            "/api/intake/barcode/777000111222"
        );
        Assert.IsNotNull(charlieBarcode);
        Assert.IsFalse(charlieBarcode.Found);

        // Bob can check out & return the shared item
        var bobCheckout = await bobClient.PostAsJsonAsync(
            $"/api/checkouts/items/{item.Id}/checkout",
            new CheckoutItemRequest(IsExternalLoan: false, ProjectOrNote: "Shelf install")
        );
        Assert.AreEqual(HttpStatusCode.OK, bobCheckout.StatusCode);

        var bobReturn = await bobClient.PostAsJsonAsync(
            $"/api/checkouts/items/{item.Id}/return",
            new ReturnItemRequest()
        );
        Assert.AreEqual(HttpStatusCode.OK, bobReturn.StatusCode);

        // Insurance preview includes shared item for Bob, excludes for Charlie
        var bobPreview = await bobClient.GetFromJsonAsync<InsuranceClaimPreviewDto>(
            "/api/insurance/preview"
        );
        Assert.IsNotNull(bobPreview);
        Assert.IsTrue(bobPreview.Items.Any(i => i.Id == item.Id));

        var charliePreview = await charlieClient.GetFromJsonAsync<InsuranceClaimPreviewDto>(
            "/api/insurance/preview"
        );
        Assert.IsNotNull(charliePreview);
        Assert.IsFalse(charliePreview.Items.Any(i => i.Id == item.Id));
    }

    [TestMethod]
    public async Task SmartSearch_SupportsHardwareSynonymsTypoToleranceAndScopedAttachmentSearch()
    {
        await RegisterAndAuthenticateAsync(_client, "search_w1@example.com", "search_w1");

        var item1Res = await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(Name: "Metric Hex Key Set", Brand: "Bondhus")
        );
        Assert.AreEqual(HttpStatusCode.Created, item1Res.StatusCode);

        var item2Res = await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(Name: "16oz Framing Hammer", Brand: "Estwing")
        );
        Assert.AreEqual(HttpStatusCode.Created, item2Res.StatusCode);

        var item3Res = await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(Name: "Espresso Machine", Brand: "Breville")
        );
        Assert.AreEqual(HttpStatusCode.Created, item3Res.StatusCode);
        var espresso = await item3Res.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(espresso);

        using var form = new MultipartFormDataContent();
        var manualBytes = Encoding.UTF8.GetBytes("Error E04 means descaling cycle required.");
        var byteContent = new ByteArrayContent(manualBytes);
        byteContent.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(byteContent, "file", "manual.txt");
        form.Add(new StringContent("2"), "attachmentType");
        var attRes = await _client.PostAsync($"/api/items/{espresso.Id}/attachments", form);
        Assert.AreEqual(HttpStatusCode.Created, attRes.StatusCode);

        // 1. Synonym query ("allen wrench" -> "Metric Hex Key Set")
        var synResult = await _client.GetFromJsonAsync<SmartSearchResponseDto>(
            "/api/search?q=allen%20wrench"
        );
        Assert.IsNotNull(synResult);
        Assert.IsTrue(synResult.ActiveItems.Any(i => i.Name == "Metric Hex Key Set"));
        Assert.IsFalse(synResult.ActiveItems.Any(i => i.Name == "Espresso Machine"));

        // 2. Fuzzy typo query ("hammaer" -> "16oz Framing Hammer")
        var fuzzyResult = await _client.GetFromJsonAsync<SmartSearchResponseDto>(
            "/api/search?q=hammaer"
        );
        Assert.IsNotNull(fuzzyResult);
        Assert.IsTrue(fuzzyResult.ActiveItems.Any(i => i.Name == "16oz Framing Hammer"));
        Assert.IsFalse(fuzzyResult.ActiveItems.Any(i => i.Name == "Espresso Machine"));

        // 3. Attachment text search toggle respected
        var noAttResult = await _client.GetFromJsonAsync<SmartSearchResponseDto>(
            "/api/search?q=descaling&includeAttachmentText=false"
        );
        Assert.IsNotNull(noAttResult);
        Assert.IsFalse(noAttResult.ActiveItems.Any(i => i.Id == espresso.Id));

        var withAttResult = await _client.GetFromJsonAsync<SmartSearchResponseDto>(
            "/api/search?q=descaling&includeAttachmentText=true"
        );
        Assert.IsNotNull(withAttResult);
        Assert.IsTrue(withAttResult.ActiveItems.Any(i => i.Id == espresso.Id));
    }

    [TestMethod]
    public async Task FullBackupZip_ExportsAndRestoresCategoriesLocationsCoverPhotosItemsAttachmentsQrsLoadoutsMaintenance()
    {
        await RegisterAndAuthenticateAsync(_client, "backup_w1@example.com", "backup_w1");

        // Seed category, location + cover photo, item + attachment + maintenance, QR, loadout
        var catRes = await _client.PostAsJsonAsync(
            "/api/categories",
            new CreateCategoryRequest("ToolsBackup")
        );
        Assert.AreEqual(HttpStatusCode.Created, catRes.StatusCode);
        var cat = await catRes.Content.ReadFromJsonAsync<CategoryDto>();
        Assert.IsNotNull(cat);

        var locRes = await _client.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest("Shed Tote", LocationNodeType.MovableContainer)
        );
        Assert.AreEqual(HttpStatusCode.Created, locRes.StatusCode);
        var loc = await locRes.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(loc);

        using (var coverForm = new MultipartFormDataContent())
        {
            var imgBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
            var imgContent = new ByteArrayContent(imgBytes);
            imgContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            coverForm.Add(imgContent, "file", "shed_cover.jpg");
            var coverRes = await _client.PostAsync(
                $"/api/locations/{loc.Id}/cover-photo",
                coverForm
            );
            Assert.AreEqual(HttpStatusCode.OK, coverRes.StatusCode);
        }

        var itemRes = await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                Name: "Backup Chainsaw",
                ItemType: ItemType.Unique,
                HomeLocationId: loc.Id,
                CategoryId: cat.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, itemRes.StatusCode);
        var item = await itemRes.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(item);

        using (var attForm = new MultipartFormDataContent())
        {
            var docBytes = Encoding.UTF8.GetBytes("Chainsaw bar oil spec 30W");
            var docContent = new ByteArrayContent(docBytes);
            docContent.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            attForm.Add(docContent, "file", "oil-spec.txt");
            attForm.Add(new StringContent("2"), "attachmentType");
            var attRes = await _client.PostAsync($"/api/items/{item.Id}/attachments", attForm);
            Assert.AreEqual(HttpStatusCode.Created, attRes.StatusCode);
        }

        var qrRes = await _client.PostAsJsonAsync(
            "/api/qrcodes/batch",
            new GenerateQrCodeBatchRequest(1, "QR", "Shed Tag")
        );
        Assert.AreEqual(HttpStatusCode.Created, qrRes.StatusCode);
        var qrs = await qrRes.Content.ReadFromJsonAsync<List<QrCodeDto>>();
        Assert.IsNotNull(qrs);
        await _client.PostAsJsonAsync(
            $"/api/qrcodes/{qrs[0].Token}/bind",
            new BindQrCodeRequest(QrTargetType.LocationNode, loc.Id)
        );

        await _client.PostAsJsonAsync(
            "/api/loadouts",
            new CreateLoadoutRequest(
                Name: "Tree Trim Loadout",
                Items: [new UpsertLoadoutItemRequest(item.Id, 1m)]
            )
        );

        await _client.PostAsJsonAsync(
            $"/api/maintenance/items/{item.Id}/schedules",
            new CreateMaintenanceScheduleRequest(
                Title: "Sharpen Chain",
                IntervalValue: 90,
                IntervalUnit: MaintenanceIntervalUnit.Days
            )
        );

        // Export Full Backup ZIP
        var zipRes = await _client.GetAsync("/api/portability/export/zip");
        Assert.AreEqual(HttpStatusCode.OK, zipRes.StatusCode);
        var zipBytes = await zipRes.Content.ReadAsByteArrayAsync();
        Assert.IsGreaterThan(0, zipBytes.Length);

        // Verify manifest.json and binary entries exist in ZIP
        using (var ms = new MemoryStream(zipBytes))
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            Assert.IsNotNull(archive.GetEntry("manifest.json"));
            Assert.IsTrue(archive.Entries.Any(e => e.FullName.StartsWith("attachments/")));
            Assert.IsTrue(archive.Entries.Any(e => e.FullName.StartsWith("location-covers/")));
        }

        // Import Dry-Run into a fresh database/factory (or second user)
        using var zipForm = new MultipartFormDataContent();
        var zipContent = new ByteArrayContent(zipBytes);
        zipContent.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        zipForm.Add(zipContent, "file", "backup.zip");
        zipForm.Add(new StringContent("true"), "dryRun");
        zipForm.Add(new StringContent("true"), "updateExisting");

        var dryRunRes = await _client.PostAsync("/api/portability/import/zip", zipForm);
        Assert.AreEqual(HttpStatusCode.OK, dryRunRes.StatusCode);
        var dryResult = await dryRunRes.Content.ReadFromJsonAsync<ImportResultDto>();
        Assert.IsNotNull(dryResult);
        Assert.IsTrue(dryResult.DryRun);
        Assert.AreEqual(0, dryResult.ErrorCount);
        Assert.IsTrue(dryResult.Rows.Any(r => r.EntityType == "QrCode"));
        Assert.IsTrue(dryResult.Rows.Any(r => r.EntityType == "Loadout"));
        Assert.IsTrue(dryResult.Rows.Any(r => r.EntityType == "Maintenance"));

        // Verify Zip-Slip traversal entry is rejected safely
        byte[] maliciousZipBytes;
        using (var msBad = new MemoryStream())
        {
            using (var badArchive = new ZipArchive(msBad, ZipArchiveMode.Create, leaveOpen: true))
            {
                var evil = badArchive.CreateEntry("../../evil.txt");
                using var w = new StreamWriter(evil.Open());
                w.Write("bad");
            }
            maliciousZipBytes = msBad.ToArray();
        }

        using var badForm = new MultipartFormDataContent();
        var badContent = new ByteArrayContent(maliciousZipBytes);
        badContent.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        badForm.Add(badContent, "file", "bad.zip");
        badForm.Add(new StringContent("true"), "dryRun");

        var badRes = await _client.PostAsync("/api/portability/import/zip", badForm);
        Assert.AreEqual(HttpStatusCode.OK, badRes.StatusCode);
        var badResult = await badRes.Content.ReadFromJsonAsync<ImportResultDto>();
        Assert.IsNotNull(badResult);
        Assert.IsGreaterThan(0, badResult.ErrorCount);
    }
}
