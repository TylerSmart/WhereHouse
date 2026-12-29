using Microsoft.Playwright;

namespace App.Client.E2ETests;

#pragma warning disable MSTEST0037

[TestClass]
public class ResponsiveAndSharedUiE2ETests : WhereHouseE2ETestBase
{
    [ClassInitialize]
    public static void ClassInit(TestContext context) => BaseClassInit(context);

    [ClassCleanup]
    public static void ClassCleanup() => BaseClassCleanup();

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MobileCircularButtonsRoutesAndDialogs_StayCircularAndWithinViewport()
    {
        await Page.SetViewportSizeAsync(360, 800);
        await Page.GotoAsync($"{Fixture.RootUri}/login");
        await Expect(Page.Locator(".auth-card")).ToBeVisibleAsync();
        await AssertNoHorizontalOverflowAsync("login at 360x800");
        await AssertButtonCircularAndCenteredAsync(
            Page.Locator("button.theme-toggle-btn"),
            360,
            "login theme toggle"
        );

        await Page.SetViewportSizeAsync(1280, 800);
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await AuthenticateAsync(Page, $"ui_check_{suffix}", $"ui_check_{suffix}@example.com");

        var quickAdd = Page.Locator("button.quick-add-btn");
        var searchBtn = Page.GetByTestId("global-search-btn");
        var scanBtn = Page.Locator("button.scan-qr-btn");
        await AssertButtonCircularAndCenteredAsync(
            searchBtn,
            1280,
            "desktop smart search",
            minSize: 34,
            maxSize: 48
        );
        await AssertButtonCircularAndCenteredAsync(
            scanBtn,
            1280,
            "desktop scan button",
            minSize: 34,
            maxSize: 48
        );
        await AssertButtonCircularAndCenteredAsync(
            quickAdd,
            1280,
            "desktop Quick Add button",
            minSize: 34,
            maxSize: 48
        );
        await AssertViewModeToggleIconsCenteredAsync(1280, "desktop dashboard (grid mode)");
        await Page.Locator("button[aria-label='Data Table View']").ClickAsync();
        await AssertViewModeToggleIconsCenteredAsync(1280, "desktop dashboard (table mode)");
        await Page.Locator("button[aria-label='Card Grid View']").ClickAsync();

        // Ctrl+K toggles Spotlight Smart Search open and closed on desktop
        await Page.Keyboard.PressAsync("Control+k");
        var searchDialog = Page.Locator("app-smart-search-dialog");
        await Expect(searchDialog).ToBeVisibleAsync();
        await Expect(searchDialog.GetByTestId("smart-search-quick-action").First)
            .ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Control+k");
        await Expect(searchDialog).Not.ToBeVisibleAsync();

        foreach (var (width, height) in new[] { (360, 800), (768, 1024) })
        {
            await Page.SetViewportSizeAsync(width, height);
            await Page.WaitForTimeoutAsync(200);

            await AssertNoHorizontalOverflowAsync($"dashboard at {width}x{height}");
            await AssertButtonCircularAndCenteredAsync(
                quickAdd,
                width,
                $"navbar Quick Add at {width}x{height}",
                minSize: 34,
                maxSize: 48
            );
            await AssertButtonCircularAndCenteredAsync(
                searchBtn,
                width,
                $"navbar Smart Search at {width}x{height}",
                minSize: 34,
                maxSize: 48
            );
            await AssertViewModeToggleIconsCenteredAsync(width, $"dashboard at {width}x{height}");

            var topActionButtons = Page.Locator(".top-actions button:visible");
            var count = await topActionButtons.CountAsync();
            for (var i = 0; i < count; i++)
            {
                var btn = topActionButtons.Nth(i);
                var box = await btn.BoundingBoxAsync();
                Assert.IsNotNull(box);
                Assert.IsTrue(
                    box.X >= -0.5f && box.X + box.Width <= width + 0.5f,
                    $"Navbar action #{i} out of bounds at {width}px ({box.X}..{box.X + box.Width})."
                );
            }
        }

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(150);

        foreach (
            var route in new[]
            {
                "/dashboard",
                "/loadouts",
                "/vault",
                "/declutter",
                "/action-center",
                "/labels",
            }
        )
        {
            await Page.GotoAsync($"{Fixture.RootUri}{route}");
            await Page.WaitForSelectorAsync(".top-bar", new() { Timeout = 15000 });
            await Page.WaitForTimeoutAsync(200);
            await AssertNoHorizontalOverflowAsync($"route {route} at 360x800");
        }

        await Page.GotoAsync($"{Fixture.RootUri}/dashboard");
        await Page.WaitForSelectorAsync(".top-bar", new() { Timeout = 15000 });

        await quickAdd.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Inventory Item" })
            .ClickAsync();
        var itemDialog = Page.Locator("app-item-dialog");
        await Expect(itemDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(itemDialog, 360, "item dialog");
        await itemDialog.Locator("button.close-btn").ClickAsync();
        await Expect(itemDialog).Not.ToBeVisibleAsync();

        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();
        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(accountDialog, 360, "account dialog");
        await accountDialog.Locator("button.close-btn").ClickAsync();
        await Expect(accountDialog).Not.ToBeVisibleAsync();

        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Customize Theme" })
            .ClickAsync();
        var themeDialog = Page.Locator("app-theme-customizer-dialog");
        await Expect(themeDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(themeDialog, 360, "theme dialog");
        await themeDialog.Locator("button.close-btn").ClickAsync();
        await Expect(themeDialog).Not.ToBeVisibleAsync();
    }

    private async Task AssertNoHorizontalOverflowAsync(string context)
    {
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, $"Horizontal overflow detected on {context}.");
    }

    private async Task AssertButtonCircularAndCenteredAsync(
        ILocator button,
        int viewportWidth,
        string label,
        float? minSize = null,
        float? maxSize = null
    )
    {
        await Expect(button).ToBeVisibleAsync();
        var box = await button.BoundingBoxAsync();
        Assert.IsNotNull(box, $"Missing bounding box for {label}.");
        Assert.IsTrue(
            box.X >= -0.5f && box.X + box.Width <= viewportWidth + 0.5f,
            $"{label} clipped horizontally ({box.X}..{box.X + box.Width}) for viewport {viewportWidth}."
        );
        Assert.IsTrue(
            Math.Abs(box.Width - box.Height) <= 1.5f,
            $"{label} must be circular (got {box.Width}x{box.Height})."
        );
        if (minSize.HasValue)
        {
            Assert.IsTrue(
                box.Width >= minSize.Value,
                $"{label} width {box.Width} below minimum {minSize.Value}."
            );
        }
        if (maxSize.HasValue)
        {
            Assert.IsTrue(
                box.Width <= maxSize.Value,
                $"{label} width {box.Width} above maximum {maxSize.Value}."
            );
        }

        var iconOffset = await button.EvaluateAsync<double[]?>(
            @"btn => {
                const icon = btn.querySelector('mat-icon');
                if (!icon) return null;
                const b = btn.getBoundingClientRect();
                const i = icon.getBoundingClientRect();
                if (i.width <= 0 || i.height <= 0) return null;
                return [
                    Math.abs((i.left + i.width / 2) - (b.left + b.width / 2)),
                    Math.abs((i.top + i.height / 2) - (b.top + b.height / 2))
                ];
            }"
        );
        if (iconOffset is not null)
        {
            Assert.IsTrue(
                iconOffset[0] <= 2.5 && iconOffset[1] <= 2.5,
                $"{label} icon should be centered (dx={iconOffset[0]:F2}, dy={iconOffset[1]:F2})."
            );
        }
    }

    private async Task AssertDialogMobileHeaderAndBoundsAsync(
        ILocator dialogRoot,
        int viewportWidth,
        string label
    )
    {
        await Page.WaitForTimeoutAsync(200);
        var box = await dialogRoot.BoundingBoxAsync();
        Assert.IsNotNull(box, $"Missing dialog box for {label}.");
        Assert.IsTrue(
            box.X >= -0.5f && box.X + box.Width <= viewportWidth + 0.5f,
            $"{label} overflows mobile viewport ({box.X}..{box.X + box.Width})."
        );

        var badge = dialogRoot.Locator(".header-icon-badge, .dialog-icon-badge").First;
        var title = dialogRoot.Locator("h2").First;
        var badgeBox = await badge.BoundingBoxAsync();
        var titleBox = await title.BoundingBoxAsync();
        Assert.IsNotNull(badgeBox, $"Missing badge box for {label}.");
        Assert.IsNotNull(titleBox, $"Missing title box for {label}.");
        Assert.IsTrue(
            badgeBox.X + badgeBox.Width <= titleBox.X + 4,
            $"{label} badge and title must sit side by side cleanly (badge right={badgeBox.X + badgeBox.Width}, title left={titleBox.X})."
        );

        var closeBtn = dialogRoot.Locator("button.close-btn").First;
        await AssertButtonCircularAndCenteredAsync(
            closeBtn,
            viewportWidth,
            $"{label} close button"
        );
    }

    private async Task AssertViewModeToggleIconsCenteredAsync(int viewportWidth, string context)
    {
        var buttons = Page.Locator(
            ".view-mode-toggle .view-toggle-btn button.mat-button-toggle-button"
        );
        var count = await buttons.CountAsync();
        Assert.AreEqual(2, count, $"Expected 2 view mode toggle buttons on {context}.");

        var firstBox = await buttons.Nth(0).BoundingBoxAsync();
        var secondBox = await buttons.Nth(1).BoundingBoxAsync();
        Assert.IsNotNull(firstBox, $"Missing first toggle button box on {context}.");
        Assert.IsNotNull(secondBox, $"Missing second toggle button box on {context}.");
        Assert.IsTrue(
            Math.Abs(firstBox.Width - secondBox.Width) <= 1.0f
                && Math.Abs(firstBox.Height - secondBox.Height) <= 1.0f,
            $"View mode toggle buttons must match dimensions on {context} (first={firstBox.Width}x{firstBox.Height}, second={secondBox.Width}x{secondBox.Height})."
        );

        for (var i = 0; i < count; i++)
        {
            var btn = buttons.Nth(i);
            await Expect(btn).ToBeVisibleAsync();
            var box = await btn.BoundingBoxAsync();
            Assert.IsNotNull(box, $"Missing bounding box for view mode toggle #{i} on {context}.");
            Assert.IsTrue(
                box.X >= -0.5f && box.X + box.Width <= viewportWidth + 0.5f,
                $"View mode toggle #{i} clipped horizontally ({box.X}..{box.X + box.Width}) for viewport {viewportWidth} on {context}."
            );

            var iconOffset = await btn.EvaluateAsync<double[]?>(
                @"el => {
                    const icon = el.querySelector('mat-icon');
                    if (!icon) return null;
                    const b = el.getBoundingClientRect();
                    const g = icon.getBoundingClientRect();
                    if (g.width <= 0 || g.height <= 0) return null;
                    return [
                        Math.abs((g.left + g.width / 2) - (b.left + b.width / 2)),
                        Math.abs((g.top + g.height / 2) - (b.top + b.height / 2))
                    ];
                }"
            );
            Assert.IsNotNull(
                iconOffset,
                $"Missing mat-icon inside view mode toggle #{i} on {context}."
            );
            Assert.IsTrue(
                iconOffset[0] <= 1.5 && iconOffset[1] <= 1.5,
                $"View mode toggle #{i} icon not centered on {context} (dx={iconOffset[0]:F2}, dy={iconOffset[1]:F2})."
            );
        }
    }
}
