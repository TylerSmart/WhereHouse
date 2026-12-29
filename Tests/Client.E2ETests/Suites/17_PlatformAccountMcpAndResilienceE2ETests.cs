using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.Client.E2ETests.Suites;

#pragma warning disable MSTEST0037

[TestClass]
public class PlatformAccountMcpAndResilienceE2ETests : WhereHouseE2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task PersistentSession_HasNoExpClaim_AndSurvivesApiOutageAcrossReloadAndRecovery()
    {
        var (username, _) = await RegisterAndLoginAsync();
        var profileBtn = Page.Locator("[aria-label='User profile and account options']");
        await Expect(profileBtn).ToBeVisibleAsync();
        await Expect(profileBtn).ToContainTextAsync(username);
        await Expect(profileBtn.Locator("mat-icon")).ToHaveTextAsync("account_circle");
        var profileBox = await profileBtn.BoundingBoxAsync();
        Assert.IsNotNull(profileBox);
        Assert.IsLessThanOrEqualTo(
            44,
            profileBox.Width,
            $"User profile button width ({profileBox.Width}) should be <= 44px"
        );

        var storageSnapshot = await Page.EvaluateAsync<string>(
            """
            () => {
                const token = localStorage.getItem('where-house-token');
                const userRaw = localStorage.getItem('where-house-user');
                let hasExp = null;
                if (token && token.split('.').length === 3) {
                    const b64 = token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
                    const payload = JSON.parse(atob(b64.padEnd(b64.length + ((4 - (b64.length % 4)) % 4), '=')));
                    hasExp = Object.prototype.hasOwnProperty.call(payload, 'exp');
                }
                return JSON.stringify({
                    hasToken: Boolean(token),
                    hasExp,
                    user: userRaw ? JSON.parse(userRaw) : null,
                });
            }
            """
        );
        using (var doc = JsonDocument.Parse(storageSnapshot))
        {
            Assert.IsTrue(doc.RootElement.GetProperty("hasToken").GetBoolean());
            Assert.IsFalse(
                doc.RootElement.GetProperty("hasExp").GetBoolean(),
                "Default session JWT should omit the exp claim so logins remain persistent."
            );
            Assert.AreEqual(
                username,
                doc.RootElement.GetProperty("user").GetProperty("username").GetString()
            );
        }

        var apiOffline = true;
        await Context.RouteAsync(
            "**/api/**",
            async route =>
            {
                if (apiOffline)
                {
                    await route.FulfillAsync(
                        new RouteFulfillOptions
                        {
                            Status = 502,
                            ContentType = "text/plain",
                            Body = "Bad Gateway",
                        }
                    );
                    return;
                }

                await route.ContinueAsync();
            }
        );

        await Page.ReloadAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/dashboard.*"));
        await Expect(Page.Locator(".user-profile-btn")).ToContainTextAsync(username);

        var banner = Page.GetByTestId("connection-banner");
        await Expect(banner).ToBeVisibleAsync();
        await Expect(banner).ToContainTextAsync("still signed in");

        await Page.SetViewportSizeAsync(360, 640);
        await Expect(banner).ToBeVisibleAsync();
        var hasHorizontalOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(
            hasHorizontalOverflow,
            "Connection banner should not cause horizontal overflow at 360px mobile width."
        );
        await Page.SetViewportSizeAsync(1280, 720);

        apiOffline = false;
        await banner.Locator("button.connection-retry-btn").ClickAsync();
        await Expect(banner).ToBeHiddenAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task PersonalAccessToken_MintInUI_ExecuteWhereHouseMcpTools_VerifyLastUsed()
    {
        await RegisterAndLoginAsync();

        await Page.Locator(".user-profile-btn").ClickAsync();
        var tokensMenuItem = Page.Locator(
            "button[mat-menu-item]",
            new() { HasText = "MCP & API Tokens" }
        );
        await Expect(tokensMenuItem).ToBeVisibleAsync();
        await tokensMenuItem.ClickAsync();

        var dialog = Page.Locator("app-account-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        var activeTab = dialog.Locator(".mat-mdc-tab[aria-selected='true']");
        await Expect(activeTab).ToContainTextAsync("MCP Tokens");
        await Expect(dialog.Locator(".mcp-config-card")).ToBeVisibleAsync();

        await dialog.Locator("input[formcontrolname='name']").FillAsync("WhereHouse E2E MCP");
        await dialog.Locator("mat-select[formcontrolname='expirationDays']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "30 days" }).ClickAsync();
        await dialog.Locator("button.generate-btn").ClickAsync();

        var secretCode = dialog.Locator(".pat-secret-value");
        await Expect(secretCode).ToBeVisibleAsync();
        var plaintextToken = (await secretCode.InnerTextAsync()).Trim();
        Assert.StartsWith("pat_", plaintextToken);

        using var httpClient = Fixture.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(new Uri(ServerUrl), "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {plaintextToken}",
                },
            },
            httpClient: httpClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        var toolNames = tools.Select(t => t.Name).ToHashSet();
        Assert.Contains("list_locations", toolNames);
        Assert.Contains("list_items", toolNames);
        Assert.Contains("create_item", toolNames);
        Assert.Contains("search_inventory", toolNames);

        var itemName = $"MCP Drill {Guid.NewGuid():N}"[..20];
        var createResult = await mcpClient.CallToolAsync(
            "create_item",
            new Dictionary<string, object?> { ["name"] = itemName }
        );
        Assert.AreNotEqual(true, createResult.IsError);
        StringAssert.Contains(((TextContentBlock)createResult.Content[0]).Text, itemName);

        await dialog.Locator("button[aria-label='Close account settings']").ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);

        await Page.Locator(".user-profile-btn").ClickAsync();
        await Page.Locator("button[mat-menu-item]", new() { HasText = "MCP & API Tokens" })
            .ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.Locator(".token-item", new() { HasText = "WhereHouse E2E MCP" }))
            .Not.ToContainTextAsync("Never used");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task PwaManifestAndServiceWorkerAssets_ServeWithExpectedMimeTypesAndHeaders()
    {
        await Page.GotoAsync($"{ServerUrl}/login");

        var manifestHref = await Page.Locator("link[rel='manifest']").GetAttributeAsync("href");
        Assert.AreEqual("site.webmanifest", manifestHref);
        Assert.AreEqual(
            "WhereHouse",
            await Page.Locator("meta[name='apple-mobile-web-app-title']")
                .GetAttributeAsync("content")
        );

        var viewportContent = await Page.Locator("meta[name='viewport']")
            .GetAttributeAsync("content");
        Assert.IsNotNull(viewportContent);
        StringAssert.Contains(viewportContent, "maximum-scale=1");
        StringAssert.Contains(viewportContent, "user-scalable=no");
        StringAssert.Contains(viewportContent, "viewport-fit=cover");

        var rootStyles = await Page.EvaluateAsync<string[]>(
            """
            () => {
                const htmlStyle = getComputedStyle(document.documentElement);
                const bodyStyle = getComputedStyle(document.body);
                return [
                    htmlStyle.overscrollBehaviorY,
                    bodyStyle.overscrollBehaviorY,
                    htmlStyle.touchAction,
                    bodyStyle.touchAction,
                ];
            }
            """
        );
        Assert.AreEqual("none", rootStyles[0]);
        Assert.AreEqual("none", rootStyles[1]);
        StringAssert.Contains(rootStyles[2], "pan-x");
        StringAssert.Contains(rootStyles[2], "pan-y");
        Assert.DoesNotContain("pinch-zoom", rootStyles[2]);
        StringAssert.Contains(rootStyles[3], "pan-x");
        StringAssert.Contains(rootStyles[3], "pan-y");
        Assert.DoesNotContain("pinch-zoom", rootStyles[3]);

        var manifestResponse = await Page.APIRequest.GetAsync($"{ServerUrl}/site.webmanifest");
        Assert.AreEqual(200, manifestResponse.Status);
        StringAssert.Contains(
            manifestResponse.Headers["content-type"],
            "application/manifest+json"
        );
        AssertNoCache(manifestResponse);

        using var manifestDoc = JsonDocument.Parse(await manifestResponse.TextAsync());
        var root = manifestDoc.RootElement;
        Assert.AreEqual("/", root.GetProperty("id").GetString());
        Assert.AreEqual("WhereHouse", root.GetProperty("name").GetString());
        Assert.AreEqual("standalone", root.GetProperty("display").GetString());

        var icons = root.GetProperty("icons").EnumerateArray().ToList();
        var purposes = icons.Select(i => i.GetProperty("purpose").GetString()).ToHashSet();
        Assert.Contains("any", purposes);
        Assert.Contains("maskable", purposes);
        Assert.Contains("monochrome", purposes);

        foreach (var icon in icons)
        {
            var src = icon.GetProperty("src").GetString()!;
            var iconResponse = await Page.APIRequest.GetAsync($"{ServerUrl}/{src.TrimStart('/')}");
            Assert.AreEqual(200, iconResponse.Status, $"Icon '{src}' failed to load.");
            var bytes = await iconResponse.BodyAsync();
            Assert.IsGreaterThan(0, bytes.Length, $"Icon '{src}' was empty.");
        }

        foreach (var swPath in new[] { "/ngsw.json", "/ngsw-worker.js", "/index.html" })
        {
            var swResp = await Page.APIRequest.GetAsync($"{ServerUrl}{swPath}");
            Assert.AreEqual(200, swResp.Status, $"Expected 200 for {swPath}");
            AssertNoCache(swResp);
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task ManualUpdateCheck_ShowsOnlyWhenInstalled_ChecksServiceWorkerAndShowsStatus()
    {
        await RegisterAndLoginAsync();
        await WaitForServiceWorkerControlAsync();

        var userMenuBtn = Page.Locator("button.user-profile-btn");
        await userMenuBtn.ClickAsync();
        await Expect(Page.GetByTestId("pwa-check-update-menu-item")).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(0);

        await Page.EvaluateAsync("() => window.dispatchEvent(new Event('appinstalled'))");

        await userMenuBtn.ClickAsync();
        var checkUpdateBtn = Page.GetByTestId("pwa-check-update-menu-item");
        await Expect(checkUpdateBtn).ToBeVisibleAsync();
        await Expect(checkUpdateBtn).ToContainTextAsync("Check for Updates");
        await checkUpdateBtn.ClickAsync();

        var snackbar = Page.Locator(
            "mat-snack-bar-container",
            new() { HasText = "WhereHouse is up to date." }
        );
        await Expect(snackbar).ToBeVisibleAsync(new() { Timeout = 15000 });

        await Page.SetViewportSizeAsync(360, 640);
        await userMenuBtn.ClickAsync();
        await Expect(checkUpdateBtn).ToBeVisibleAsync();
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, "User menu overflowed at 360px mobile viewport.");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator(".cdk-overlay-backdrop")).ToHaveCountAsync(0);
        await Page.SetViewportSizeAsync(1280, 720);
    }

    private async Task WaitForServiceWorkerControlAsync()
    {
        var controlled = await Page.EvaluateAsync<bool>(
            """
            async () => {
                if (!('serviceWorker' in navigator)) return false;
                await navigator.serviceWorker.ready;
                if (navigator.serviceWorker.controller) return true;
                return await new Promise((resolve) => {
                    const timeout = setTimeout(() => resolve(Boolean(navigator.serviceWorker.controller)), 10000);
                    navigator.serviceWorker.addEventListener('controllerchange', () => {
                        clearTimeout(timeout);
                        resolve(true);
                    }, { once: true });
                });
            }
            """
        );

        if (!controlled)
        {
            await Page.ReloadAsync();
            controlled = await Page.EvaluateAsync<bool>(
                "async () => { await navigator.serviceWorker.ready; return Boolean(navigator.serviceWorker.controller); }"
            );
        }

        Assert.IsTrue(
            controlled,
            "Expected Angular Service Worker (ngsw-worker.js) to control the page."
        );
    }

    private static void AssertNoCache(IAPIResponse response)
    {
        var cacheControl = response.Headers["cache-control"];
        StringAssert.Contains(cacheControl, "no-cache");
        StringAssert.Contains(cacheControl, "must-revalidate");
    }
}
