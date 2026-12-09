using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.ActionCenter;
using App.Core.Authentication;
using App.Core.Categories;
using App.Core.Items;
using App.Core.Locations;
using App.Core.Portability;
using App.Core.QrCodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class WhereHouseSecurityHardeningIntegrationTests
{
    [TestMethod]
    public async Task NonOwnerCannotHijackOwnershipViaIsPrivate_AndPrivateScanAuditRedactsMetadata()
    {
        using var factory = new AppWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );

        using var ownerClient = factory.CreateClient();
        var ownerReg = await ownerClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("whowner@example.com", "whowner", "Password123!")
        );
        ownerReg.EnsureSuccessStatusCode();
        var ownerAuth = await ownerReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(ownerAuth);
        Assert.IsTrue(ownerAuth.IsAdmin);
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            ownerAuth.Token
        );

        var inviteResp = await ownerClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Household Member")
        );
        inviteResp.EnsureSuccessStatusCode();
        var invite = await inviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(invite);

        using var memberClient = factory.CreateClient();
        var memberReg = await memberClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "whmember@example.com",
                "whmember",
                "Password123!",
                invite.PlaintextToken
            )
        );
        memberReg.EnsureSuccessStatusCode();
        var memberAuth = await memberReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(memberAuth);
        Assert.IsFalse(memberAuth.IsAdmin);
        memberClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            memberAuth.Token
        );

        // 1. Non-admin cannot invoke Admin-only scheduled notification processing
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.PostAsync("/api/action-center/digest/process-scheduled", null)
            ).StatusCode
        );
        var ownerDigestResp = await ownerClient.PostAsync(
            "/api/action-center/digest/process-scheduled",
            null
        );
        Assert.AreNotEqual(HttpStatusCode.Forbidden, ownerDigestResp.StatusCode);

        // 2. Owner creates public location + public item + private item
        var destLocResp = await ownerClient.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest("Garage", LocationNodeType.FixedLocation)
        );
        destLocResp.EnsureSuccessStatusCode();
        var destLoc = await destLocResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(destLoc);

        var pubItemResp = await ownerClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest("Shared Drill", HomeLocationId: destLoc.Id, IsPrivate: false)
        );
        pubItemResp.EnsureSuccessStatusCode();
        var pubItem = await pubItemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(pubItem);

        var privItemResp = await ownerClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest("Secret Gift Ring", HomeLocationId: destLoc.Id, IsPrivate: true)
        );
        privItemResp.EnsureSuccessStatusCode();
        var privItem = await privItemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(privItem);

        // 3. Non-owner attempting to flip IsPrivate = true on owner's public location/item -> 403 Forbidden
        var hijackLocResp = await memberClient.PutAsJsonAsync(
            $"/api/locations/{destLoc.Id}",
            new UpdateLocationNodeRequest(destLoc.Name, destLoc.NodeType, IsPrivate: true)
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, hijackLocResp.StatusCode);

        var hijackItemResp = await memberClient.PutAsJsonAsync(
            $"/api/items/{pubItem.Id}",
            new UpdateItemRequest(
                pubItem.Name,
                pubItem.ItemType,
                HomeLocationId: destLoc.Id,
                IsPrivate: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, hijackItemResp.StatusCode);

        var importHijackResp = await memberClient.PostAsJsonAsync(
            "/api/portability/import/json",
            new JsonImportRequest(
                $$"""
                {"formatVersion":"1.0","categories":[],"locations":[],"items":[{"shortCode":"{{pubItem.ShortCode}}","name":"{{pubItem.Name}}","itemType":0,"status":0,"condition":0,"currentQuantity":1,"isPrivate":true}]}
                """,
                DryRun: false,
                UpdateExisting: true
            )
        );
        importHijackResp.EnsureSuccessStatusCode();
        var importHijackResult =
            await importHijackResp.Content.ReadFromJsonAsync<ImportResultDto>();
        Assert.IsNotNull(importHijackResult);
        Assert.AreEqual(1, importHijackResult.ErrorCount);
        var pubItemAfterImport = await ownerClient.GetFromJsonAsync<ItemDto>(
            $"/api/items/{pubItem.Id}"
        );
        Assert.IsNotNull(pubItemAfterImport);
        Assert.IsFalse(pubItemAfterImport.IsPrivate);

        // 4. Member scanning private item's short code in bulk-move-audit sees redacted metadata
        var auditResp = await memberClient.PostAsJsonAsync(
            "/api/scan/bulk-move-audit",
            new BulkScanAuditRequest(destLoc.Id, [privItem.ShortCode])
        );
        auditResp.EnsureSuccessStatusCode();
        var auditResult = await auditResp.Content.ReadFromJsonAsync<BulkScanAuditResponseDto>();
        Assert.IsNotNull(auditResult);
        var entry = auditResult.Results.Single();
        Assert.AreEqual(BulkAuditOutcomeType.SkippedPrivate, entry.Outcome);
        Assert.IsNull(entry.EntityId);
        Assert.AreEqual("Private Item", entry.EntityName);
        Assert.IsNull(entry.EntityShortCode);
    }

    [TestMethod]
    public async Task NonAdminIsBlockedFromAdminResources_AndUserDeletionReassignsHouseholdOwnership()
    {
        using var factory = new AppWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "Open")
        );

        using var adminClient = factory.CreateClient();
        var adminReg = await adminClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("rbadmin@example.com", "rbadmin", "Password123!")
        );
        adminReg.EnsureSuccessStatusCode();
        var adminAuth = await adminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        Assert.IsTrue(adminAuth.IsAdmin);
        Assert.AreEqual(AppRoles.Admin, adminAuth.Role);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        using var memberClient = factory.CreateClient();
        var memberReg = await memberClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("rbmember@example.com", "rbmember", "Password123!")
        );
        memberReg.EnsureSuccessStatusCode();
        var memberAuth = await memberReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(memberAuth);
        Assert.IsFalse(memberAuth.IsAdmin);
        Assert.AreEqual(AppRoles.User, memberAuth.Role);
        memberClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            memberAuth.Token
        );

        // Admin creates a location, public item, category, and shared notification channel
        var adminLocResp = await adminClient.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest("Main Garage", LocationNodeType.FixedLocation)
        );
        adminLocResp.EnsureSuccessStatusCode();
        var adminLoc = await adminLocResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(adminLoc);

        var adminCatResp = await adminClient.PostAsJsonAsync(
            "/api/categories",
            new CreateCategoryRequest("Tools")
        );
        adminCatResp.EnsureSuccessStatusCode();
        var adminCat = await adminCatResp.Content.ReadFromJsonAsync<CategoryDto>();
        Assert.IsNotNull(adminCat);

        var adminItemResp = await adminClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                "Table Saw",
                ItemType.Unique,
                HomeLocationId: adminLoc.Id,
                CategoryId: adminCat.Id
            )
        );
        adminItemResp.EnsureSuccessStatusCode();
        var adminItem = await adminItemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(adminItem);

        var sharedChannelResp = await adminClient.PostAsJsonAsync(
            "/api/action-center/channels",
            new CreateNotificationChannelRequest(
                "Household Alerts",
                NotificationChannelType.Ntfy,
                IsEnabled: true,
                IsSharedHouseholdChannel: true,
                EndpointUrl: "https://ntfy.sh/wh-household-test"
            )
        );
        sharedChannelResp.EnsureSuccessStatusCode();
        var sharedChannel =
            await sharedChannelResp.Content.ReadFromJsonAsync<NotificationChannelDto>();
        Assert.IsNotNull(sharedChannel);

        // Member is blocked from deleting locations, mutating categories, deleting admin's item,
        // or creating/deleting shared household notification channels
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.DeleteAsync($"/api/locations/{adminLoc.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.PostAsJsonAsync(
                    "/api/categories",
                    new CreateCategoryRequest("Member Category")
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.PutAsJsonAsync(
                    $"/api/categories/{adminCat.Id}",
                    new UpdateCategoryRequest("Renamed Tools")
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.DeleteAsync($"/api/categories/{adminCat.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.DeleteAsync($"/api/items/{adminItem.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.PostAsJsonAsync(
                    "/api/action-center/channels",
                    new CreateNotificationChannelRequest(
                        "Unauthorized Shared",
                        NotificationChannelType.Ntfy,
                        IsEnabled: true,
                        IsSharedHouseholdChannel: true,
                        EndpointUrl: "https://ntfy.sh/wh-unauth"
                    )
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.DeleteAsync($"/api/action-center/channels/{sharedChannel.Id}")
            ).StatusCode
        );

        // Member CAN create and delete their own item and their own personal channel
        var memberLocResp = await memberClient.PostAsJsonAsync(
            "/api/locations",
            new CreateLocationNodeRequest("Member Shed", LocationNodeType.FixedLocation)
        );
        memberLocResp.EnsureSuccessStatusCode();
        var memberLoc = await memberLocResp.Content.ReadFromJsonAsync<LocationNodeDto>();
        Assert.IsNotNull(memberLoc);

        var memberOwnItemResp = await memberClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(
                "Member Disposable Draft",
                ItemType.Unique,
                HomeLocationId: memberLoc.Id
            )
        );
        memberOwnItemResp.EnsureSuccessStatusCode();
        var memberOwnItem = await memberOwnItemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(memberOwnItem);

        var memberOwnDeleteResp = await memberClient.DeleteAsync($"/api/items/{memberOwnItem.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, memberOwnDeleteResp.StatusCode);

        // Member creates a surviving item in their location before Admin removes them
        var survivingItemResp = await memberClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest("Household Drill", ItemType.Unique, HomeLocationId: memberLoc.Id)
        );
        survivingItemResp.EnsureSuccessStatusCode();
        var survivingItem = await survivingItemResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(survivingItem);

        // Admin deletes member; owned location and item are reassigned cleanly to admin
        var deleteMemberResp = await adminClient.DeleteAsync($"/api/account/users/{memberAuth.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, deleteMemberResp.StatusCode);

        var reassignedLoc = await adminClient.GetFromJsonAsync<LocationNodeDto>(
            $"/api/locations/{memberLoc.Id}"
        );
        Assert.IsNotNull(reassignedLoc);
        Assert.AreEqual(adminAuth.Id, reassignedLoc.OwnerId);

        var reassignedItem = await adminClient.GetFromJsonAsync<ItemDto>(
            $"/api/items/{survivingItem.Id}"
        );
        Assert.IsNotNull(reassignedItem);
        Assert.AreEqual(adminAuth.Id, reassignedItem.OwnerId);

        // Admin can delete non-private item, category, and location
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (await adminClient.DeleteAsync($"/api/items/{adminItem.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (await adminClient.DeleteAsync($"/api/categories/{adminCat.Id}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.NoContent,
            (await adminClient.DeleteAsync($"/api/locations/{adminLoc.Id}")).StatusCode
        );
    }
}
