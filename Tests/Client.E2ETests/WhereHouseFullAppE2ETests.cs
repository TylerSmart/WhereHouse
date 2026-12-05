using System;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Playwright;
using Microsoft.Playwright.MSTest;

namespace App.Client.E2ETests;

#pragma warning disable MSTEST0037

[TestClass]
public class WhereHouseFullAppE2ETests : WhereHouseE2ETestBase
{
    [ClassInitialize]
    public static void ClassInit(TestContext context) => BaseClassInit(context);

    [ClassCleanup]
    public static void ClassCleanup() => BaseClassCleanup();

    [TestMethod]
    public async Task SetupAndAuth_ResponsiveViewport_EliminatesHorizontalScrollbars()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await AuthenticateAsync(Page, $"resp_user_{suffix}", $"resp_user_{suffix}@example.com");

        var viewports = new (int Width, int Height)[]
        {
            (1920, 1080), // Desktop
            (1280, 800), // Narrow Desktop / Laptop
            (768, 1024), // Tablet
            (375, 812), // Mobile Phone
        };

        foreach (var (width, height) in viewports)
        {
            await Page.SetViewportSizeAsync(width, height);
            await Page.WaitForTimeoutAsync(300);

            var hasHorizontalScroll = await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth"
            );

            Assert.IsFalse(
                hasHorizontalScroll,
                $"Horizontal scrollbar detected at viewport {width}x{height} (scrollWidth: "
                    + await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")
                    + $" vs innerWidth: {width})"
            );
        }
    }

    [TestMethod]
    public async Task TopNavbar_SmartSearchAndKbdPill_HasSpacing()
    {
        await Page.SetViewportSizeAsync(1600, 900);
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await AuthenticateAsync(Page, $"search_user_{suffix}", $"search_user_{suffix}@example.com");

        var trigger = Page.Locator(".smart-search-shortcut-btn");
        await Expect(trigger).ToBeVisibleAsync();

        var kbdPill = Page.Locator(".kbd-pill");
        await Expect(kbdPill).ToBeVisibleAsync();

        var marginLeft = await kbdPill.EvaluateAsync<string>(
            "el => window.getComputedStyle(el).marginLeft"
        );
        Assert.AreNotEqual(
            "0px",
            marginLeft,
            "Expected margin-left on .kbd-pill to provide spacing"
        );
    }

    [TestMethod]
    public async Task EmptyState_Actions_HaveProperIconSizes()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await AuthenticateAsync(Page, $"empty_user_{suffix}", $"empty_user_{suffix}@example.com");

        var emptyActions = Page.Locator(".empty-actions button");
        var count = await emptyActions.CountAsync();
        Assert.IsTrue(count > 0, "Expected empty state action buttons to be visible");

        for (var i = 0; i < count; i++)
        {
            var btnIcon = emptyActions.Nth(i).Locator("mat-icon");
            var iconHeight = await btnIcon.EvaluateAsync<int>("el => el.clientHeight");
            Assert.IsTrue(
                iconHeight <= 28,
                $"Expected empty state action button icon height <= 28px, but was {iconHeight}px"
            );
        }
    }

    [TestMethod]
    public async Task ContainerDialog_ColorSwatches_DoNotDisplayRawHexCodes()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await AuthenticateAsync(Page, $"color_user_{suffix}", $"color_user_{suffix}@example.com");

        // Open Add Container dialog
        var addBtn = Page.Locator("button", new() { HasText = "Add Container" }).First;
        if (!await addBtn.IsVisibleAsync())
        {
            await Page.Locator(".quick-add-btn").ClickAsync();
            addBtn = Page.Locator(
                "button[role='menuitem']",
                new() { HasText = "Movable Container" }
            );
        }
        await addBtn.ClickAsync();

        var dialog = Page.Locator("mat-dialog-container");
        await Expect(dialog).ToBeVisibleAsync();

        // Switch to Movable Container if not already selected
        var containerRadio = dialog.Locator(
            "mat-radio-button",
            new() { HasText = "Movable Container" }
        );
        if (await containerRadio.IsVisibleAsync())
        {
            await containerRadio.ClickAsync();
        }

        // Check color swatches
        var swatchBtns = dialog.Locator(".color-swatch-btn");
        var swatchCount = await swatchBtns.CountAsync();
        Assert.IsTrue(swatchCount > 0, "Expected preset color swatches to be rendered");

        for (var i = 0; i < swatchCount; i++)
        {
            var text = await swatchBtns.Nth(i).InnerTextAsync();
            Assert.IsFalse(
                text.Contains('#'),
                $"Swatch button should not display raw hex code, but got text: '{text}'"
            );
        }

        // Check custom native color picker
        var nativeColorPicker = dialog.Locator("input[type='color'].color-picker-native");
        await Expect(nativeColorPicker.First).ToBeVisibleAsync();

        // Close dialog
        await dialog.Locator("button", new() { HasText = "Cancel" }).ClickAsync();
    }

    [TestMethod]
    public async Task ItemDialog_MaterialDatepicker_AndQuickPresets()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await AuthenticateAsync(Page, $"item_user_{suffix}", $"item_user_{suffix}@example.com");

        // Open Add Item dialog
        var addItemBtn = Page.Locator("button", new() { HasText = "Add Item" }).First;
        if (!await addItemBtn.IsVisibleAsync())
        {
            await Page.Locator(".quick-add-btn").ClickAsync();
            addItemBtn = Page.Locator(
                "button[role='menuitem']",
                new() { HasText = "Inventory Item" }
            );
        }
        await addItemBtn.ClickAsync();

        var dialog = Page.Locator("mat-dialog-container");
        await Expect(dialog).ToBeVisibleAsync();

        // Verify MatDatepicker toggles exist (at least 3: purchaseDate, returnWindowEndDate, warrantyExpirationDate)
        var datepickerToggles = dialog.Locator("mat-datepicker-toggle");
        var toggleCount = await datepickerToggles.CountAsync();
        Assert.IsTrue(
            toggleCount >= 3,
            $"Expected at least 3 mat-datepicker-toggle components, found {toggleCount}"
        );

        // Verify Quick Presets are rendered
        var preset14d = dialog.Locator(".preset-chip-btn", new() { HasText = "+14d" });
        await Expect(preset14d).ToBeVisibleAsync();

        var preset1yr = dialog.Locator(".preset-chip-btn", new() { HasText = "+1 yr" });
        await Expect(preset1yr).ToBeVisibleAsync();

        // Click preset +14d and verify return window input is populated
        await preset14d.ClickAsync();
        var returnDateInput = dialog.Locator("input[formControlName='returnWindowEndDate']");
        var returnVal = await returnDateInput.InputValueAsync();
        Assert.IsFalse(
            string.IsNullOrWhiteSpace(returnVal),
            "Expected return window input to be populated after clicking preset"
        );

        // Check Secret / Gift Mode toggle shows household sharing select
        var privateToggle = dialog.Locator("mat-slide-toggle[formControlName='isPrivate']");
        await privateToggle.ClickAsync();

        var householdSelect = dialog.Locator("mat-select[formControlName='sharedWithUserIds']");
        await Expect(householdSelect).ToBeVisibleAsync();

        // Close dialog
        await dialog.Locator("button", new() { HasText = "Cancel" }).ClickAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task Dialogs_MaxWidth_DoNotExceedBudget()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await AuthenticateAsync(Page, $"diag_user_{suffix}", $"diag_user_{suffix}@example.com");

        // Open Category Manager via User Menu
        await OpenToolsMenuAndSelectAsync(Page, "Manage Categories & Templates");

        var catDialog = Page.Locator("mat-dialog-container");
        await Expect(catDialog).ToBeVisibleAsync();
        var catWidth = await catDialog.EvaluateAsync<int>("el => el.clientWidth");
        Assert.IsTrue(
            catWidth <= 720,
            $"Expected Category Manager dialog clientWidth <= 720px, but was {catWidth}px"
        );
        await catDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Page.WaitForSelectorAsync(
            "mat-dialog-container",
            new() { State = WaitForSelectorState.Detached }
        );

        // Open Smart Search dialog via top-bar button
        await Page.Locator(".smart-search-shortcut-btn").ClickAsync();

        var searchDialog = Page.Locator("mat-dialog-container");
        await Expect(searchDialog).ToBeVisibleAsync();
        var searchWidth = await searchDialog.EvaluateAsync<int>("el => el.clientWidth");
        Assert.IsTrue(
            searchWidth <= 900,
            $"Expected Smart Search dialog clientWidth <= 900px, but was {searchWidth}px"
        );
        await searchDialog.Locator("button[aria-label='Close smart search']").ClickAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task DeclutterGraveyard_InfiniteLoop_Eliminated()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await AuthenticateAsync(
            Page,
            $"declutter_user_{suffix}",
            $"declutter_user_{suffix}@example.com"
        );

        var stagedCallCount = 0;
        Page.Request += (_, req) =>
        {
            if (req.Url.Contains("/api/lifecycle/staged"))
            {
                stagedCallCount++;
            }
        };

        // Navigate to Declutter workspace via top-bar nav link
        await Page.Locator(".declutter-nav-btn").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("/declutter"));
        await Expect(Page.Locator(".workspace-page")).ToBeVisibleAsync();

        // Wait 2.5 seconds to observe if an infinite loop re-triggers the call
        await Page.WaitForTimeoutAsync(2500);

        Assert.IsTrue(
            stagedCallCount <= 1,
            $"Expected at most 1 network call to /api/lifecycle/staged upon opening Declutter workspace, but got {stagedCallCount} calls!"
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task Dashboard_MainContentAndLayout_FillsFullViewportAndContentHeight()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await Page.SetViewportSizeAsync(1920, 1400);
        var token = await AuthenticateAsync(
            Page,
            $"height_user_{suffix}",
            $"height_user_{suffix}@example.com"
        );

        await Expect(Page.Locator("#main-content")).ToBeVisibleAsync();

        var shortViewportGeometry = await Page.EvaluateAsync<double[]>(
            """
            () => {
              const main = document.querySelector('#main-content')?.getBoundingClientRect();
              const dash = document.querySelector('app-dashboard')?.getBoundingClientRect();
              const layout = document.querySelector('.dashboard-layout')?.getBoundingClientRect();
              const body = document.querySelector('.dashboard-body')?.getBoundingClientRect();
              const sidebar = document.querySelector('.location-tree-sidebar')?.getBoundingClientRect();
              return [
                window.innerHeight,
                main ? main.bottom : 0,
                dash ? dash.bottom : 0,
                layout ? layout.bottom : 0,
                body ? body.bottom : 0,
                sidebar ? sidebar.bottom : 0
              ];
            }
            """
        );

        Assert.IsTrue(
            shortViewportGeometry[1] >= shortViewportGeometry[0] - 1,
            $"Expected #main-content bottom ({shortViewportGeometry[1]}) to reach viewport height ({shortViewportGeometry[0]})."
        );
        Assert.IsTrue(
            shortViewportGeometry[2] >= shortViewportGeometry[0] - 1,
            $"Expected app-dashboard bottom ({shortViewportGeometry[2]}) to reach viewport height ({shortViewportGeometry[0]})."
        );
        Assert.IsTrue(
            shortViewportGeometry[3] >= shortViewportGeometry[0] - 1,
            $"Expected .dashboard-layout bottom ({shortViewportGeometry[3]}) to reach viewport height ({shortViewportGeometry[0]})."
        );
        Assert.IsTrue(
            shortViewportGeometry[4] >= shortViewportGeometry[0] - 1,
            $"Expected .dashboard-body bottom ({shortViewportGeometry[4]}) to reach viewport height ({shortViewportGeometry[0]})."
        );
        Assert.IsTrue(
            shortViewportGeometry[5] >= shortViewportGeometry[0] - 1,
            $"Expected .location-tree-sidebar bottom ({shortViewportGeometry[5]}) to reach viewport height ({shortViewportGeometry[0]})."
        );

        // Seed enough items to overflow a standard desktop viewport (> 1200px tall)
        for (var i = 1; i <= 18; i++)
        {
            await CreateItemViaApiAsync(token, $"Tall Height Item {i:D2}");
        }

        await Page.SetViewportSizeAsync(1440, 1010);
        await Page.ReloadAsync();
        await Expect(Page.Locator(".item-card").First).ToBeVisibleAsync();

        var overflowGeometry = await Page.EvaluateAsync<double[]>(
            """
            () => {
              const main = document.querySelector('#main-content')?.getBoundingClientRect();
              const dash = document.querySelector('app-dashboard')?.getBoundingClientRect();
              const layout = document.querySelector('.dashboard-layout')?.getBoundingClientRect();
              const body = document.querySelector('.dashboard-body')?.getBoundingClientRect();
              const explorer = document.querySelector('.explorer-content')?.getBoundingClientRect();
              return [
                window.innerHeight,
                main ? main.height : 0,
                dash ? dash.height : 0,
                layout ? layout.height : 0,
                body ? body.height : 0,
                explorer ? explorer.height : 0
              ];
            }
            """
        );

        Assert.IsTrue(
            overflowGeometry[5] > 1200,
            $"Expected seeded .explorer-content height > 1200px, but got {overflowGeometry[5]}px."
        );
        Assert.IsTrue(
            overflowGeometry[1] >= overflowGeometry[5] - 1,
            $"Expected #main-content height ({overflowGeometry[1]}) >= .explorer-content height ({overflowGeometry[5]})."
        );
        Assert.IsTrue(
            overflowGeometry[2] >= overflowGeometry[5] - 1,
            $"Expected app-dashboard height ({overflowGeometry[2]}) >= .explorer-content height ({overflowGeometry[5]})."
        );
        Assert.IsTrue(
            overflowGeometry[3] >= overflowGeometry[5] - 1,
            $"Expected .dashboard-layout height ({overflowGeometry[3]}) >= .explorer-content height ({overflowGeometry[5]})."
        );
        Assert.IsTrue(
            overflowGeometry[4] >= overflowGeometry[5] - 1,
            $"Expected .dashboard-body height ({overflowGeometry[4]}) >= .explorer-content height ({overflowGeometry[5]})."
        );
    }
}
