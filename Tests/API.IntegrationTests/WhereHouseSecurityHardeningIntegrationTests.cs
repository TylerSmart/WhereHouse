using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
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
}
