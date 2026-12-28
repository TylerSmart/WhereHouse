using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using App.Core.Authentication;
using App.Core.Integrations;
using App.Core.Items;
using App.Core.Locations;
using Microsoft.Playwright;

namespace App.Client.E2ETests.Suites;

#pragma warning disable MSTEST0037

[TestClass]
public class Phase14ImprovementsE2ETests : WhereHouseE2ETestBase
{
    private static readonly byte[] SamplePngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
    );

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task Vault_FullBackupZipExportAndDryRunImport_Succeeds()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var token = await AuthenticateAsync(
            Page,
            $"zip_user_{suffix}",
            $"zip_{suffix}@example.com"
        );

        var loc = await CreateLocationViaApiAsync(
            token,
            $"Workshop_{suffix}",
            LocationNodeType.FixedLocation
        );
        await CreateItemViaApiAsync(token, $"Router Plane_{suffix}", ItemType.Unique, loc.Id);

        await OpenToolsMenuAndSelectAsync(Page, "Import / Export CSV & ZIP");
        var workspace = Page.Locator(".workspace-page");
        await Expect(workspace).ToBeVisibleAsync();

        var downloadTask = Page.WaitForDownloadAsync();
        await workspace.GetByTestId("export-full-zip-btn").ClickAsync();
        var download = await downloadTask;
        Assert.IsTrue(
            download.SuggestedFilename.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
        );

        var tempZip = Path.Combine(Path.GetTempPath(), $"wherehouse_backup_{suffix}.zip");
        try
        {
            await download.SaveAsAsync(tempZip);
            Assert.IsTrue(new FileInfo(tempZip).Length > 0);

            await workspace.Locator(".mat-mdc-tab", new() { HasText = "Bulk Import" }).ClickAsync();

            var formatSelect = workspace.Locator(".import-config-row mat-select").First;
            await formatSelect.ClickAsync();
            await Page.Locator("mat-option", new() { HasText = "Full Backup Archive (.zip)" })
                .ClickAsync();

            var fileInput = workspace.Locator("input[type='file'].hidden-file-input");
            await fileInput.SetInputFilesAsync(tempZip);

            await workspace
                .Locator("button", new() { HasText = "Run Dry-Run Preview" })
                .ClickAsync();

            var statusBanner = workspace.Locator(".dry-run-status");
            await Expect(statusBanner).ToContainTextAsync("DRY-RUN VALIDATION");
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                File.Delete(tempZip);
            }
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task Dashboard_ItemPhotoThumbnailAndInspectorDrawer_WorksEndToEnd()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var token = await AuthenticateAsync(
            Page,
            $"drawer_user_{suffix}",
            $"drawer_{suffix}@example.com"
        );

        var item = await CreateItemViaApiAsync(
            token,
            $"Brass Fasteners_{suffix}",
            ItemType.Quantity,
            quantity: 2
        );

        using var apiClient = CreateAuthenticatedApiClient(token);
        using var form = new MultipartFormDataContent();
        using var fileContent = new ByteArrayContent(SamplePngBytes);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        form.Add(fileContent, "file", "fasteners.png");
        form.Add(new StringContent("0"), "attachmentType");
        form.Add(new StringContent("true"), "isPrimaryPhoto");
        var uploadResp = await apiClient.PostAsync($"/api/items/{item.Id}/attachments", form);
        uploadResp.EnsureSuccessStatusCode();

        await Page.GotoAsync($"{Fixture.RootUri}/dashboard");
        await Page.WaitForSelectorAsync(".top-bar");

        var itemCard = Page.Locator(".item-card", new() { HasText = item.Name });
        await Expect(itemCard).ToBeVisibleAsync();

        var thumbImg = itemCard.Locator("app-auth-image img").First;
        await Expect(thumbImg).ToBeVisibleAsync();
        await Expect(thumbImg).ToHaveAttributeAsync("src", new Regex("^blob:"));

        await itemCard.Locator(".item-name-btn").ClickAsync();

        var drawer = Page.Locator("app-item-detail-drawer");
        await Expect(drawer).ToBeVisibleAsync();
        await Expect(drawer).ToContainTextAsync(item.Name);

        await drawer.Locator("button[aria-label='Increase quantity']").ClickAsync();
        await Expect(drawer).ToContainTextAsync("3");

        await drawer.Locator("button", new() { HasText = "Edit Item" }).ClickAsync();
        var editDialog = Page.Locator("app-item-dialog");
        await Expect(editDialog).ToBeVisibleAsync();
        await CloseActiveDialogAsync(Page);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task Dashboard_SubtreeToggleTreeFilterAndPinboardMap_WorkEndToEnd()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var token = await AuthenticateAsync(
            Page,
            $"pinmap_user_{suffix}",
            $"pinmap_{suffix}@example.com"
        );

        var garage = await CreateLocationViaApiAsync(
            token,
            $"Garage_{suffix}",
            LocationNodeType.FixedLocation
        );
        var bin = await CreateLocationViaApiAsync(
            token,
            $"ScrewsBin_{suffix}",
            LocationNodeType.MovableContainer,
            parentId: garage.Id
        );
        var nestedItem = await CreateItemViaApiAsync(
            token,
            $"Pocket Hole Screws_{suffix}",
            ItemType.Quantity,
            locationId: bin.Id,
            quantity: 50
        );

        using var apiClient = CreateAuthenticatedApiClient(token);
        using var coverForm = new MultipartFormDataContent();
        using var imgContent = new ByteArrayContent(SamplePngBytes);
        imgContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        coverForm.Add(imgContent, "file", "garage-wall.png");
        var coverResp = await apiClient.PostAsync(
            $"/api/locations/{garage.Id}/cover-photo",
            coverForm
        );
        coverResp.EnsureSuccessStatusCode();

        await Page.GotoAsync($"{Fixture.RootUri}/dashboard");
        await Page.WaitForSelectorAsync(".top-bar");

        // Filter tree and toggle collapse/expand
        var treeFilter = Page.GetByTestId("tree-filter-input");
        await treeFilter.FillAsync(garage.Name);
        var garageTreeNode = Page.Locator(".tree-node-item", new() { HasText = garage.Name }).First;
        await Expect(garageTreeNode).ToBeVisibleAsync();
        await garageTreeNode.ClickAsync();

        await treeFilter.FillAsync(string.Empty);
        await Page.GetByTestId("tree-collapse-all-btn").ClickAsync();
        await Page.GetByTestId("tree-expand-all-btn").ClickAsync();

        // Include subtree toggle reveals item in child bin
        var subtreeToggle = Page.GetByTestId("include-subtree-toggle");
        await subtreeToggle.ClickAsync();
        await Expect(Page.Locator(".item-card", new() { HasText = nestedItem.Name }))
            .ToBeVisibleAsync();

        // Open 2D pinboard map, edit pins, place pin on child bin, then click placed pin to navigate
        await Page.GetByTestId("toggle-pinboard-map-btn").ClickAsync();
        var mapView = Page.GetByTestId("location-map-view");
        await Expect(mapView).ToBeVisibleAsync();

        await mapView.GetByTestId("toggle-pin-edit-btn").ClickAsync();
        await mapView.Locator(".palette-chip-btn", new() { HasText = bin.Name }).ClickAsync();

        var stage = mapView.Locator(".pinboard-stage");
        var box = await stage.BoundingBoxAsync();
        Assert.IsNotNull(box);
        await Page.Mouse.ClickAsync(box.X + box.Width * 0.4f, box.Y + box.Height * 0.5f);

        var placedPin = mapView.GetByTestId($"map-pin-{bin.ShortCode}");
        await Expect(placedPin).ToBeVisibleAsync();

        await mapView.GetByTestId("toggle-pin-edit-btn").ClickAsync();
        await placedPin.ClickAsync();

        await Expect(Page.Locator(".selected-node-banner")).ToContainTextAsync(bin.Name);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task Upkeep_ShoppingListAndCoverageDismissal_WorkEndToEnd()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var token = await AuthenticateAsync(
            Page,
            $"upkeep_p14_{suffix}",
            $"upkeep_p14_{suffix}@example.com"
        );

        using var apiClient = CreateAuthenticatedApiClient(token);
        var lowStockResp = await apiClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                Name: $"Heat Shrink Pack_{suffix}",
                ItemType: ItemType.Quantity,
                CurrentQuantity: 1m,
                MinQuantity: 5m,
                Retailer: $"McMaster_{suffix}"
            )
        );
        lowStockResp.EnsureSuccessStatusCode();

        var coverageResp = await apiClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                Name: $"Soldering Station_{suffix}",
                ItemType: ItemType.Unique,
                WarrantyExpirationDate: DateTimeOffset.UtcNow.AddDays(5)
            )
        );
        coverageResp.EnsureSuccessStatusCode();

        await Page.GotoAsync($"{Fixture.RootUri}/action-center");
        await Page.WaitForSelectorAsync(".top-bar");

        await Page.GetByTestId("open-shopping-list-btn").ClickAsync();
        var listDialog = await WaitForActiveDialogAsync(Page);
        await Expect(listDialog).ToContainTextAsync($"McMaster_{suffix}");
        await Expect(listDialog.GetByTestId("copy-markdown-list-btn")).ToBeVisibleAsync();
        await Expect(listDialog.GetByTestId("copy-text-list-btn")).ToBeVisibleAsync();
        await Expect(listDialog.GetByTestId("download-csv-list-btn")).ToBeVisibleAsync();
        await CloseActiveDialogAsync(Page);

        var dismissBtn = Page.GetByTestId("dismiss-coverage-btn").First;
        await Expect(dismissBtn).ToBeVisibleAsync();
        await dismissBtn.ClickAsync();
        await Expect(Page.Locator(".workspace-page"))
            .Not.ToContainTextAsync($"Soldering Station_{suffix}");

        await Page.ReloadAsync();
        await Expect(Page.Locator(".workspace-page"))
            .Not.ToContainTextAsync($"Soldering Station_{suffix}");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task RapidIntakeAiTab_ScannerCameraAndHomeAssistantIntegration_WorkEndToEnd()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var token = await AuthenticateAsync(
            Page,
            $"p14_int_{suffix}",
            $"p14_int_{suffix}@example.com"
        );
        await CreateItemViaApiAsync(token, $"Calipers_{suffix}");

        // Verify Rapid Intake AI Photo Scan tab renders cleanly
        await Page.GotoAsync($"{Fixture.RootUri}/dashboard");
        await Page.WaitForSelectorAsync(".top-bar");
        await OpenQuickAddAndSelectAsync(Page, "Rapid Intake Mode");
        var rapidDialog = await WaitForActiveDialogAsync(Page);
        await rapidDialog.GetByTestId("rapid-ai-tab").ClickAsync();
        await Expect(rapidDialog.GetByTestId("ai-photo-scan-panel")).ToBeVisibleAsync();
        await CloseActiveDialogAsync(Page);

        // Verify Scanner dialog camera trigger button renders
        await Page.Locator(".scan-qr-btn").ClickAsync();
        var scannerDialog = await WaitForActiveDialogAsync(Page);
        await Expect(scannerDialog.Locator("button[aria-label='Use Device Camera']").First)
            .ToBeVisibleAsync();
        await CloseActiveDialogAsync(Page);

        // Verify Upkeep Notification Settings -> Home Assistant YAML snippet + PAT API summary
        await Page.GotoAsync($"{Fixture.RootUri}/action-center");
        await Page.GetByTestId("upkeep-notification-settings-btn").ClickAsync();
        var channelsPanel = Page.GetByTestId("external-channels-panel");
        await Expect(channelsPanel).ToBeVisibleAsync();
        await channelsPanel.GetByTestId("ha-snippet-toggle").ClickAsync();
        var yamlCard = channelsPanel.GetByTestId("ha-yaml-snippet");
        await Expect(yamlCard).ToContainTextAsync("/api/integrations/home-assistant/summary");

        using var jwtClient = CreateAuthenticatedApiClient(token);
        var patResp = await jwtClient.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest($"HA_{suffix}")
        );
        patResp.EnsureSuccessStatusCode();
        var pat = await patResp.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(pat);

        using var patClient = Fixture.CreateClient();
        patClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            pat.PlaintextToken
        );
        var haResp = await patClient.GetAsync("/api/integrations/home-assistant/summary");
        Assert.AreEqual(HttpStatusCode.OK, haResp.StatusCode);
        var summary = await haResp.Content.ReadFromJsonAsync<HomeAssistantSummaryDto>();
        Assert.IsNotNull(summary);
        Assert.IsTrue(summary.ActiveItemsCount >= 1);
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task OfflineMode_QueuesMutationAndReplaysOnReconnect()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var token = await AuthenticateAsync(
            Page,
            $"offline_user_{suffix}",
            $"offline_{suffix}@example.com"
        );

        var item = await CreateItemViaApiAsync(
            token,
            $"Drywall Anchors_{suffix}",
            ItemType.Quantity,
            quantity: 3
        );

        await Page.GotoAsync($"{Fixture.RootUri}/dashboard");
        await Page.WaitForSelectorAsync(".top-bar");

        var itemCard = Page.Locator(".item-card", new() { HasText = item.Name });
        await Expect(itemCard).ToBeVisibleAsync();

        await Page.Context.SetOfflineAsync(true);
        var offlineBanner = Page.GetByTestId("offline-sync-banner");
        await Expect(offlineBanner).ToBeVisibleAsync();
        await Expect(offlineBanner).ToContainTextAsync("Offline mode active");

        await itemCard.Locator("button[aria-label='Increase quantity']").ClickAsync();
        await Expect(offlineBanner).ToContainTextAsync("1 queued change");
        await Expect(itemCard).ToContainTextAsync("4");

        await Page.Context.SetOfflineAsync(false);
        await Expect(offlineBanner).ToBeHiddenAsync(new() { Timeout = 10000 });

        await Page.ReloadAsync();
        var reloadedCard = Page.Locator(".item-card", new() { HasText = item.Name });
        await Expect(reloadedCard).ToBeVisibleAsync();
        await Expect(reloadedCard).ToContainTextAsync("4");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs * 2, CooperativeCancellation = true)]
    public async Task VisualGeometry_DesktopAndMobile_LightAndDark_ZeroErrorsOrOverflow()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var token = await AuthenticateAsync(Page, $"qa_user_{suffix}", $"qa_{suffix}@example.com");

        var garage = await CreateLocationViaApiAsync(
            token,
            $"Workshop_{suffix}",
            LocationNodeType.FixedLocation
        );
        var bin = await CreateLocationViaApiAsync(
            token,
            $"Parts Drawer_{suffix}",
            LocationNodeType.MovableContainer,
            parentId: garage.Id
        );

        using var apiClient = CreateAuthenticatedApiClient(token);
        using var coverForm = new MultipartFormDataContent();
        using var coverContent = new ByteArrayContent(SamplePngBytes);
        coverContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        coverForm.Add(coverContent, "file", "workshop-cover.png");
        (
            await apiClient.PostAsync($"/api/locations/{garage.Id}/cover-photo", coverForm)
        ).EnsureSuccessStatusCode();

        (
            await apiClient.PatchAsJsonAsync(
                $"/api/locations/{bin.Id}/pin",
                new UpdateLocationPinRequest(0.35, 0.45)
            )
        ).EnsureSuccessStatusCode();

        var itemResp = await apiClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                Name: $"M4 Socket Screws_{suffix}",
                ItemType: ItemType.Quantity,
                HomeLocationId: garage.Id,
                CurrentQuantity: 1m,
                MinQuantity: 5m,
                Retailer: "McMaster-Carr",
                WarrantyExpirationDate: DateTimeOffset.UtcNow.AddDays(5)
            )
        );
        itemResp.EnsureSuccessStatusCode();
        var item = await itemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(item);

        using var attForm = new MultipartFormDataContent();
        using var attContent = new ByteArrayContent(SamplePngBytes);
        attContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        attForm.Add(attContent, "file", "screws.png");
        attForm.Add(new StringContent("0"), "attachmentType");
        attForm.Add(new StringContent("true"), "isPrimaryPhoto");
        (
            await apiClient.PostAsync($"/api/items/{item.Id}/attachments", attForm)
        ).EnsureSuccessStatusCode();

        var loanedItem = await CreateItemViaApiAsync(
            token,
            $"Laser Level_{suffix}",
            ItemType.Unique,
            locationId: garage.Id
        );
        (
            await apiClient.PostAsJsonAsync(
                $"/api/checkouts/items/{loanedItem.Id}/checkout",
                new App.Core.Checkouts.CheckoutItemRequest(
                    IsExternalLoan: true,
                    BorrowerName: "Alex",
                    ExpectedReturnAt: DateTimeOffset.UtcNow.AddDays(-2)
                )
            )
        ).EnsureSuccessStatusCode();

        var consoleErrors = new List<string>();
        var pageErrors = new List<string>();
        var serverErrors = new List<string>();
        Page.Console += (_, msg) =>
        {
            if (msg.Type == "error")
                consoleErrors.Add(msg.Text);
        };
        Page.PageError += (_, err) => pageErrors.Add(err);
        Page.Response += (_, res) =>
        {
            if (res.Status >= 500)
                serverErrors.Add($"{res.Status} {res.Url}");
        };

        var modes = new[]
        {
            (Name: "desktop-light", Width: 1440, Height: 900, ThemeLabel: "Light"),
            (Name: "mobile-light", Width: 360, Height: 800, ThemeLabel: "Light"),
            (Name: "desktop-dark", Width: 1440, Height: 900, ThemeLabel: "Dark"),
            (Name: "mobile-dark", Width: 360, Height: 800, ThemeLabel: "Dark"),
        };

        foreach (var mode in modes)
        {
            await Page.SetViewportSizeAsync(mode.Width, mode.Height);
            await Page.GotoAsync($"{Fixture.RootUri}/dashboard");
            await Page.WaitForSelectorAsync(".top-bar");

            // Select theme cleanly via top bar menu
            await Page.Locator("button[aria-label^='Theme:']").ClickAsync();
            await Page.Locator("button[role='menuitem']", new() { HasText = mode.ThemeLabel })
                .ClickAsync();

            // Close mobile drawer if auto-opened or ensure main dashboard visible
            await AssertViewportGeometryAsync($"{mode.Name}-dashboard");

            // Open Pinboard Map on desktop views to inspect 2D pins + geometry
            if (mode.Width >= 1024)
            {
                await Page.Locator(".tree-node-item", new() { HasText = garage.Name })
                    .First.ClickAsync();
                await Page.GetByTestId("toggle-pinboard-map-btn").ClickAsync();
                await Expect(Page.GetByTestId("location-map-view")).ToBeVisibleAsync();
                await AssertViewportGeometryAsync($"{mode.Name}-pinboard-map");
            }

            // Inspect Item Detail Drawer
            var itemNameBtn = Page.Locator(
                ".item-card .item-name-btn",
                new() { HasText = item.Name }
            ).First;
            if (await itemNameBtn.IsVisibleAsync())
            {
                await itemNameBtn.ClickAsync();
                await Expect(Page.Locator("app-item-detail-drawer")).ToBeVisibleAsync();
                await AssertViewportGeometryAsync($"{mode.Name}-item-drawer");
                await CloseActiveDialogAsync(Page);
            }

            // Upkeep Workspace & Shopping List Dialog
            await Page.GotoAsync($"{Fixture.RootUri}/action-center");
            await Expect(Page.Locator(".workspace-page")).ToBeVisibleAsync();
            await AssertViewportGeometryAsync($"{mode.Name}-upkeep");

            await Page.GetByTestId("open-shopping-list-btn").ClickAsync();
            await Expect(Page.Locator("app-shopping-list-dialog")).ToBeVisibleAsync();
            await Expect(Page.GetByTestId("download-csv-list-btn")).ToBeVisibleAsync();
            await Page.WaitForTimeoutAsync(250);
            await AssertViewportGeometryAsync($"{mode.Name}-shopping-list");
            await CloseActiveDialogAsync(Page);

            // Rapid Intake Dialog (Entry + AI tab)
            await OpenQuickAddAndSelectAsync(Page, "Rapid Intake Mode");
            var rapidDialog = await WaitForActiveDialogAsync(Page);
            await rapidDialog.GetByTestId("rapid-ai-tab").ClickAsync();
            await AssertViewportGeometryAsync($"{mode.Name}-rapid-intake-ai");
            await CloseActiveDialogAsync(Page);

            // Labels & Vault & Notification External Channels (desktop pass captures all modals)
            if (mode.Name.StartsWith("desktop", StringComparison.Ordinal))
            {
                await Page.GotoAsync($"{Fixture.RootUri}/labels");
                await Expect(Page.Locator(".workspace-page")).ToBeVisibleAsync();
                await AssertViewportGeometryAsync($"{mode.Name}-labels");

                await Page.GotoAsync($"{Fixture.RootUri}/vault?tab=portability");
                await Expect(Page.GetByTestId("export-full-zip-btn")).ToBeVisibleAsync();
                await AssertViewportGeometryAsync($"{mode.Name}-vault");

                await Page.GotoAsync($"{Fixture.RootUri}/action-center");
                await Page.GetByTestId("upkeep-notification-settings-btn").ClickAsync();
                var channelsPanel = Page.GetByTestId("external-channels-panel");
                await Expect(channelsPanel).ToBeVisibleAsync();
                await channelsPanel.GetByTestId("ha-snippet-toggle").ClickAsync();
                await AssertViewportGeometryAsync($"{mode.Name}-external-channels");
                await CloseActiveDialogAsync(Page);
            }
        }

        Assert.AreEqual(
            0,
            consoleErrors.Count,
            $"Unexpected console errors: {string.Join(" | ", consoleErrors)}"
        );
        Assert.AreEqual(
            0,
            pageErrors.Count,
            $"Unexpected page errors: {string.Join(" | ", pageErrors)}"
        );
        Assert.AreEqual(
            0,
            serverErrors.Count,
            $"Unexpected 5xx responses: {string.Join(" | ", serverErrors)}"
        );
    }

    private sealed class ViewportGeometryReport
    {
        public int ScrollWidth { get; set; }
        public int ClientWidth { get; set; }
        public string[] BadIconButtons { get; set; } = [];
    }

    private async Task AssertViewportGeometryAsync(string label)
    {
        var report = await Page.EvaluateAsync<ViewportGeometryReport>(
            """
            () => {
              const badIconButtons = [];
              const iconButtons = document.querySelectorAll('button[mat-icon-button], a[mat-icon-button]');
              for (const btn of iconButtons) {
                const style = window.getComputedStyle(btn);
                if (style.display === 'none' || style.visibility === 'hidden') continue;
                const r = btn.getBoundingClientRect();
                if (r.width === 0 && r.height === 0) continue;
                if (Math.abs(r.width - r.height) > 1.5) {
                  badIconButtons.push(`${btn.getAttribute('aria-label') || btn.className}: ${r.width.toFixed(1)}x${r.height.toFixed(1)}`);
                }
              }
              return {
                scrollWidth: document.documentElement.scrollWidth,
                clientWidth: document.documentElement.clientWidth,
                badIconButtons
              };
            }
            """
        );

        Assert.IsNotNull(report);
        Assert.IsTrue(
            report.ScrollWidth <= report.ClientWidth + 1,
            $"Horizontal overflow on '{label}': scrollWidth={report.ScrollWidth}, clientWidth={report.ClientWidth}"
        );
        Assert.AreEqual(
            0,
            report.BadIconButtons.Length,
            $"Non-1:1 icon buttons on '{label}': {string.Join(", ", report.BadIconButtons)}"
        );

        var screenshotDir = Environment.GetEnvironmentVariable("WHEREHOUSE_QA_SCREENSHOT_DIR");
        if (!string.IsNullOrWhiteSpace(screenshotDir))
        {
            Directory.CreateDirectory(screenshotDir);
            await Page.ScreenshotAsync(
                new PageScreenshotOptions
                {
                    Path = Path.Combine(screenshotDir, $"qa-{label}.png"),
                    FullPage = false,
                }
            );
        }
    }
}
