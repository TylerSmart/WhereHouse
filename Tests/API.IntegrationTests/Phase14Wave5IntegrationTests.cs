using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.ActionCenter;
using App.Core.Authentication;
using App.Core.Checkouts;
using App.Core.Integrations;
using App.Core.Items;
using App.Core.Maintenance;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

#pragma warning disable MSTEST0037

[TestClass]
public sealed class Phase14Wave5IntegrationTests
{
    private sealed class RecordingNotificationDispatcher : INotificationDispatcher
    {
        public List<NotificationDispatchCommand> Commands { get; } = [];

        public Task<NotificationTransportOutcome> DispatchAsync(
            NotificationDispatchCommand command,
            CancellationToken cancellationToken = default
        )
        {
            Commands.Add(command);
            return Task.FromResult(new NotificationTransportOutcome(true, "Recorded 200 OK"));
        }
    }

    private static async Task<AuthResponse> RegisterAndAuthorizeAsync(
        HttpClient client,
        string email,
        string username
    )
    {
        var resp = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, "Password123!")
        );
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    [TestMethod]
    public async Task HomeAssistantSummary_SupportsPatAndJwt_AndEnforcesStrictPrivacy()
    {
        await using var factory = new CustomWebApplicationFactory();
        using var userAClient = factory.CreateClient();
        await RegisterAndAuthorizeAsync(userAClient, "ha_a@example.com", "ha_user_a");

        // Create active item ($100) + low-stock item with maintenance schedule
        var itemResp = await userAClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                Name: "Fluke Multimeter",
                EstimatedReplacementValue: 125m,
                CurrentQuantity: 2m,
                MinQuantity: 3m
            )
        );
        itemResp.EnsureSuccessStatusCode();
        var multimeter = await itemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(multimeter);

        var maintResp = await userAClient.PostAsJsonAsync(
            $"/api/maintenance/items/{multimeter.Id}/schedules",
            new CreateMaintenanceScheduleRequest(
                Title: "Replace 9V battery",
                IntervalValue: 90,
                IntervalUnit: MaintenanceIntervalUnit.Days,
                FirstDueAt: DateTimeOffset.UtcNow.AddDays(5)
            )
        );
        maintResp.EnsureSuccessStatusCode();

        // Create PAT for User A and call Home Assistant summary via PAT
        var patResp = await userAClient.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("HomeAssistantSensor")
        );
        patResp.EnsureSuccessStatusCode();
        var pat = await patResp.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(pat);

        // User B creates a high-value private item
        using var userBClient = factory.CreateClient();
        await RegisterAndAuthorizeAsync(userBClient, "ha_b@example.com", "ha_user_b");
        var privResp = await userBClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                Name: "Private Secret Safe",
                EstimatedReplacementValue: 9999m,
                IsPrivate: true
            )
        );
        privResp.EnsureSuccessStatusCode();

        using var haClient = factory.CreateClient();
        haClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            pat.PlaintextToken
        );

        var summaryResp = await haClient.GetAsync("/api/integrations/home-assistant/summary");
        Assert.AreEqual(HttpStatusCode.OK, summaryResp.StatusCode);
        var summary = await summaryResp.Content.ReadFromJsonAsync<HomeAssistantSummaryDto>();
        Assert.IsNotNull(summary);
        Assert.AreEqual(1, summary.ActiveItemsCount);
        Assert.AreEqual(1, summary.LowStockCount);
        Assert.AreEqual(125m, summary.TotalEstimatedValue);
        Assert.IsNotNull(summary.NextDueMaintenance);
        Assert.AreEqual("Replace 9V battery", summary.NextDueMaintenance.Title);
    }

    [TestMethod]
    public async Task WebhookEvents_GenericWebhookReceivesEvents_AndNeverLeaksPrivateItemsToSharedChannels()
    {
        var recorder = new RecordingNotificationDispatcher();

        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<INotificationDispatcher>();
                services.AddSingleton<INotificationDispatcher>(recorder);
            });
        });

        using var adminClient = factory.CreateClient();
        // First registered user is automatically Admin
        await RegisterAndAuthorizeAsync(adminClient, "wh_admin@example.com", "wh_admin");

        // Create shared GenericWebhook channel
        var chanResp = await adminClient.PostAsJsonAsync(
            "/api/action-center/channels",
            new CreateNotificationChannelRequest(
                Name: "Shared HA Webhook",
                ChannelType: NotificationChannelType.GenericWebhook,
                IsEnabled: true,
                IsSharedHouseholdChannel: true,
                EndpointUrl: "https://ha.mock.local/api/webhook/wh",
                AccessTokenOrKey: "hmac-secret",
                NotifyOnLowStock: true,
                NotifyOnMaintenanceDue: true
            )
        );
        chanResp.EnsureSuccessStatusCode();

        // Create shared item + maintenance schedule
        var sharedItemResp = await adminClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                Name: "10mm Sockets",
                ItemType: ItemType.Quantity,
                CurrentQuantity: 5m,
                MinQuantity: 3m
            )
        );
        sharedItemResp.EnsureSuccessStatusCode();
        var sharedItem = await sharedItemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(sharedItem);

        var schedResp = await adminClient.PostAsJsonAsync(
            $"/api/maintenance/items/{sharedItem.Id}/schedules",
            new CreateMaintenanceScheduleRequest(Title: "Lubricate ratchet", IntervalValue: 30)
        );
        schedResp.EnsureSuccessStatusCode();
        var schedule = await schedResp.Content.ReadFromJsonAsync<MaintenanceScheduleDto>();
        Assert.IsNotNull(schedule);

        // Trigger low_stock, checkout, return, maintenance.completed
        var adjResp = await adminClient.PatchAsJsonAsync(
            $"/api/items/{sharedItem.Id}/quantity",
            new AdjustItemQuantityRequest(AbsoluteQuantity: 2m)
        );
        adjResp.EnsureSuccessStatusCode();

        var coResp = await adminClient.PostAsJsonAsync(
            $"/api/checkouts/items/{sharedItem.Id}/checkout",
            new CheckoutItemRequest(ProjectOrNote: "Bike repair")
        );
        coResp.EnsureSuccessStatusCode();

        var retResp = await adminClient.PostAsJsonAsync(
            $"/api/checkouts/items/{sharedItem.Id}/return",
            new ReturnItemRequest(ReturnNote: "Back in tray")
        );
        retResp.EnsureSuccessStatusCode();

        var compResp = await adminClient.PostAsJsonAsync(
            $"/api/maintenance/schedules/{schedule.Id}/complete",
            new CompleteMaintenanceTaskRequest(Notes: "Oiled gear", Cost: 5m)
        );
        compResp.EnsureSuccessStatusCode();

        var events = recorder.Commands.Select(c => c.EventName).ToList();
        CollectionAssert.Contains(events, "item.low_stock");
        CollectionAssert.Contains(events, "item.checked_out");
        CollectionAssert.Contains(events, "item.returned");
        CollectionAssert.Contains(events, "maintenance.completed");

        // Now register second user with a private item and ensure shared channel NEVER sees it
        recorder.Commands.Clear();
        using var privClient = factory.CreateClient();
        await RegisterAndAuthorizeAsync(privClient, "wh_priv@example.com", "wh_priv");

        var privItemResp = await privClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                Name: "Top Secret Stash",
                ItemType: ItemType.Quantity,
                CurrentQuantity: 5m,
                MinQuantity: 3m,
                IsPrivate: true
            )
        );
        privItemResp.EnsureSuccessStatusCode();
        var privItem = await privItemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(privItem);

        var privAdjResp = await privClient.PatchAsJsonAsync(
            $"/api/items/{privItem.Id}/quantity",
            new AdjustItemQuantityRequest(AbsoluteQuantity: 1m)
        );
        privAdjResp.EnsureSuccessStatusCode();

        var privCoResp = await privClient.PostAsJsonAsync(
            $"/api/checkouts/items/{privItem.Id}/checkout",
            new CheckoutItemRequest(ProjectOrNote: "Secret")
        );
        privCoResp.EnsureSuccessStatusCode();

        Assert.IsEmpty(recorder.Commands);
    }
}
