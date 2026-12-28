using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.ActionCenter;
using App.Core.Authentication;
using App.Core.Items;
using App.Core.Locations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

#pragma warning disable MSTEST0037

[TestClass]
public sealed class Phase14Wave3IntegrationTests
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
    public async Task Locations_TotalSubtreeItemCount_RollsUpHierarchicallyAndExcludesPrivateChildren()
    {
        await RegisterAndAuthenticateAsync(_client, "rollup_owner@example.com", "rollup_owner");

        using var otherClient = _factory.CreateClient();
        await RegisterAndAuthenticateAsync(otherClient, "rollup_other@example.com", "rollup_other");

        var rootResp = await _client.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest("Garage", LocationNodeType.FixedLocation)
        );
        var root = await rootResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(root);

        var rackResp = await _client.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest(
                "Rack A",
                LocationNodeType.FixedLocation,
                ParentId: root.Id
            )
        );
        var rack = await rackResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(rack);

        var binResp = await _client.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest(
                "Bin 1",
                LocationNodeType.MovableContainer,
                ParentId: rack.Id
            )
        );
        var bin = await binResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(bin);

        var secretBinResp = await _client.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest(
                "Secret Vault",
                LocationNodeType.MovableContainer,
                ParentId: rack.Id,
                IsPrivate: true
            )
        );
        var secretBin = await secretBinResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(secretBin);

        // 1 item directly in Garage, 1 in Bin 1, 1 in Secret Vault
        await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest("Floor Jack", HomeLocationId: root.Id)
        );
        await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest("Socket Set", HomeLocationId: bin.Id)
        );
        await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest("Gift Watch", HomeLocationId: secretBin.Id, IsPrivate: true)
        );

        // Owner sees all 3 items in Garage's subtree
        var ownerTree = await _client.GetFromJsonAsync<List<LocationTreeNodeDto>>(
            "/api/locations/tree"
        );
        Assert.IsNotNull(ownerTree);
        var ownerGarageTree = ownerTree.Single(n => n.Id == root.Id);
        Assert.AreEqual(1, ownerGarageTree.ItemCount);
        Assert.AreEqual(3, ownerGarageTree.TotalSubtreeItemCount);

        var ownerGarageNode = await _client.GetFromJsonAsync<LocationNodeDto>(
            $"/api/locations/{root.Id}"
        );
        Assert.IsNotNull(ownerGarageNode);
        Assert.AreEqual(3, ownerGarageNode.TotalSubtreeItemCount);

        // Other household user only sees 2 items in Garage's subtree (Secret Vault excluded)
        var otherNodes = await otherClient.GetFromJsonAsync<List<LocationNodeDto>>(
            "/api/locations"
        );
        Assert.IsNotNull(otherNodes);
        var otherGarage = otherNodes.Single(n => n.Id == root.Id);
        Assert.AreEqual(1, otherGarage.ItemCount);
        Assert.AreEqual(2, otherGarage.TotalSubtreeItemCount);
    }

    [TestMethod]
    public async Task Locations_UpdatePin_ValidatesCoordinatesAndPersistsAndUnpins()
    {
        await RegisterAndAuthenticateAsync(_client, "pin_user@example.com", "pin_user");

        var rootResp = await _client.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest("Workshop", LocationNodeType.FixedLocation)
        );
        var root = await rootResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(root);

        var shelfResp = await _client.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest(
                "Shelf B",
                LocationNodeType.FixedLocation,
                ParentId: root.Id
            )
        );
        var shelf = await shelfResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(shelf);

        // Root location cannot be pinned
        var rootPinAttempt = await _client.PatchAsJsonAsync(
            $"/api/locations/{root.Id}/pin",
            new UpdateLocationPinRequest(0.5, 0.5)
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, rootPinAttempt.StatusCode);

        // Out of range coordinates rejected
        var invalidRangeAttempt = await _client.PatchAsJsonAsync(
            $"/api/locations/{shelf.Id}/pin",
            new UpdateLocationPinRequest(1.5, 0.5)
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, invalidRangeAttempt.StatusCode);

        // Half-null coordinates rejected
        var halfNullAttempt = await _client.PatchAsJsonAsync(
            $"/api/locations/{shelf.Id}/pin",
            new UpdateLocationPinRequest(0.3, null)
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, halfNullAttempt.StatusCode);

        // Valid pin persists
        var validResp = await _client.PatchAsJsonAsync(
            $"/api/locations/{shelf.Id}/pin",
            new UpdateLocationPinRequest(0.25, 0.75)
        );
        Assert.AreEqual(HttpStatusCode.OK, validResp.StatusCode);
        var pinned = await validResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(pinned);
        Assert.AreEqual(0.25, pinned.MapPinX!.Value, 0.0001);
        Assert.AreEqual(0.75, pinned.MapPinY!.Value, 0.0001);

        // Unpin clears both coordinates
        var unpinResp = await _client.PatchAsJsonAsync(
            $"/api/locations/{shelf.Id}/pin",
            new UpdateLocationPinRequest(null, null)
        );
        Assert.AreEqual(HttpStatusCode.OK, unpinResp.StatusCode);
        var unpinned = await unpinResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(unpinned);
        Assert.IsNull(unpinned.MapPinX);
        Assert.IsNull(unpinned.MapPinY);
    }

    [TestMethod]
    public async Task ActionCenter_DismissCoverageAlert_HidesUntilDateChanges()
    {
        await RegisterAndAuthenticateAsync(_client, "cov_w3@example.com", "cov_w3");

        var initialWarrantyDate = DateTimeOffset.UtcNow.AddDays(10);
        var itemResp = await _client.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                "espresso Grinder",
                ItemType: ItemType.Unique,
                WarrantyExpirationDate: initialWarrantyDate,
                Retailer: "Seattle Coffee Gear"
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, itemResp.StatusCode);
        var item = await itemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(item);

        var overviewBefore = await _client.GetFromJsonAsync<ActionCenterOverviewDto>(
            "/api/action-center?coverageWindowDays=30"
        );
        Assert.IsNotNull(overviewBefore);
        Assert.IsTrue(
            overviewBefore.ExpiringCoverages.Any(c =>
                c.ItemId == item.Id && c.AlertType == WarrantyOrReturnAlertType.WarrantyExpiration
            )
        );

        // Dismiss warranty alert
        var dismissResp = await _client.PostAsJsonAsync(
            $"/api/action-center/coverages/{item.Id}/dismiss",
            new DismissCoverageAlertRequest(WarrantyOrReturnAlertType.WarrantyExpiration)
        );
        Assert.AreEqual(HttpStatusCode.NoContent, dismissResp.StatusCode);

        var overviewDismissed = await _client.GetFromJsonAsync<ActionCenterOverviewDto>(
            "/api/action-center?coverageWindowDays=30"
        );
        Assert.IsNotNull(overviewDismissed);
        Assert.IsFalse(
            overviewDismissed.ExpiringCoverages.Any(c =>
                c.ItemId == item.Id && c.AlertType == WarrantyOrReturnAlertType.WarrantyExpiration
            )
        );

        // Updating WarrantyExpirationDate clears dismissal so alert returns
        var newDate = DateTimeOffset.UtcNow.AddDays(15);
        var updateResp = await _client.PutAsJsonAsync(
            $"/api/items/{item.Id}",
            new UpdateItemRequest(item.Name, item.ItemType, WarrantyExpirationDate: newDate)
        );
        Assert.AreEqual(HttpStatusCode.OK, updateResp.StatusCode);

        var overviewReappeared = await _client.GetFromJsonAsync<ActionCenterOverviewDto>(
            "/api/action-center?coverageWindowDays=30"
        );
        Assert.IsNotNull(overviewReappeared);
        Assert.IsTrue(
            overviewReappeared.ExpiringCoverages.Any(c =>
                c.ItemId == item.Id && c.AlertType == WarrantyOrReturnAlertType.WarrantyExpiration
            )
        );
    }
}
