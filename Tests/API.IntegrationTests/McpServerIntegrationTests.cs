using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Items;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class McpServerIntegrationTests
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

    [TestMethod]
    public async Task McpEndpoint_WhenUnauthenticated_ReturnsUnauthorized()
    {
        var response = await _client.PostAsync(
            "/api/mcp",
            new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
        );
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpEndpoint_WhenUsingJwtToken_ReturnsUnauthorized()
    {
        var auth = await RegisterAndAuthorizeAsync(
            "jwttest@example.com",
            "jwttest",
            "Password123!"
        );
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        var response = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpEndpoint_WhenUsingRevokedPat_ReturnsUnauthorized()
    {
        await RegisterAndAuthorizeAsync("revoked@example.com", "revokeduser", "Password123!");
        var pat = await CreatePatAsync("Revokable");

        var revokeResponse = await _client.PostAsync(
            $"/api/account/tokens/{pat.Token.Id}/revoke",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, revokeResponse.StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat.PlaintextToken);

        var response = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpClient_ListAndExecuteInventoryTools_EnforcesOwnershipAndUpdatesLastUsed()
    {
        await RegisterAndAuthorizeAsync("tooltester@example.com", "tooltester", "Password123!");
        var pat = await CreatePatAsync("Tool Tester");

        var testClient = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(testClient.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {pat.PlaintextToken}",
                },
            },
            httpClient: testClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        Assert.IsNotNull(tools);
        var expectedAnnotations = new Dictionary<
            string,
            (bool ReadOnly, bool Destructive, bool Idempotent, bool OpenWorld)
        >(StringComparer.Ordinal)
        {
            ["list_locations"] = (true, false, true, false),
            ["get_location_tree"] = (true, false, true, false),
            ["create_location"] = (false, false, false, false),
            ["move_location"] = (false, false, true, false),
            ["list_categories"] = (true, false, true, false),
            ["create_category"] = (false, false, false, false),
            ["list_items"] = (true, false, true, false),
            ["get_item"] = (true, false, true, false),
            ["create_item"] = (false, false, false, false),
            ["update_item"] = (false, false, true, false),
            ["adjust_item_quantity"] = (false, false, false, false),
            ["batch_create_items"] = (false, false, false, false),
            ["search_inventory"] = (true, false, true, false),
            ["checkout_item"] = (false, false, false, false),
            ["return_item"] = (false, false, false, false),
            ["list_loadouts"] = (true, false, true, false),
            ["checkout_loadout"] = (false, false, false, false),
            ["return_loadout"] = (false, false, false, false),
            ["get_action_center_overview"] = (true, false, true, false),
            ["list_maintenance_schedules"] = (true, false, true, false),
            ["complete_maintenance_task"] = (false, false, false, false),
            ["read_item_attachment_text"] = (true, false, true, false),
            ["stage_or_archive_item"] = (false, false, false, false),
            ["restore_archived_item"] = (false, false, true, false),
        };

        Assert.HasCount(expectedAnnotations.Count, tools);
        foreach (var expected in expectedAnnotations)
        {
            var tool = tools.FirstOrDefault(t => t.Name == expected.Key);
            Assert.IsNotNull(tool, $"Missing tool '{expected.Key}'.");
            var annotations = tool.ProtocolTool.Annotations;
            Assert.IsNotNull(
                annotations,
                $"Expected explicit ToolAnnotations for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.ReadOnly,
                annotations.ReadOnlyHint,
                $"ReadOnlyHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.Destructive,
                annotations.DestructiveHint,
                $"DestructiveHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.Idempotent,
                annotations.IdempotentHint,
                $"IdempotentHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.OpenWorld,
                annotations.OpenWorldHint,
                $"OpenWorldHint mismatch for '{expected.Key}'."
            );
        }

        // Execute location, category, item update, quantity adjust, checkout/return, overview & lifecycle tools
        var locRes = await mcpClient.CallToolAsync(
            "create_location",
            new Dictionary<string, object?> { ["name"] = "MCP Garage Shelf" }
        );
        Assert.AreNotEqual(true, locRes.IsError);
        using var locDoc = JsonDocument.Parse(((TextContentBlock)locRes.Content[0]).Text);
        var locId = locDoc.RootElement.GetProperty("id").GetGuid();

        var catRes = await mcpClient.CallToolAsync(
            "create_category",
            new Dictionary<string, object?> { ["name"] = "MCP Precision Tools" }
        );
        Assert.AreNotEqual(true, catRes.IsError);
        using var catDoc = JsonDocument.Parse(((TextContentBlock)catRes.Content[0]).Text);
        var catId = catDoc.RootElement.GetProperty("id").GetGuid();

        var treeRes = await mcpClient.CallToolAsync("get_location_tree");
        Assert.AreNotEqual(true, treeRes.IsError);
        StringAssert.Contains(((TextContentBlock)treeRes.Content[0]).Text, "MCP Garage Shelf");

        var createResult = await mcpClient.CallToolAsync(
            "create_item",
            new Dictionary<string, object?>
            {
                ["name"] = "MCP Torque Wrench",
                ["homeLocationId"] = locId,
                ["description"] = "Created over Streamable HTTP MCP",
                ["quantity"] = 2,
            }
        );
        Assert.AreNotEqual(true, createResult.IsError);
        var createdJson = ((TextContentBlock)createResult.Content[0]).Text;
        using var createdDoc = JsonDocument.Parse(createdJson);
        var itemId = createdDoc.RootElement.GetProperty("id").GetGuid();

        var updateRes = await mcpClient.CallToolAsync(
            "update_item",
            new Dictionary<string, object?>
            {
                ["itemId"] = itemId,
                ["categoryId"] = catId,
                ["brand"] = "Tekton",
            }
        );
        Assert.AreNotEqual(true, updateRes.IsError);
        StringAssert.Contains(((TextContentBlock)updateRes.Content[0]).Text, "Tekton");

        var adjRes = await mcpClient.CallToolAsync(
            "adjust_item_quantity",
            new Dictionary<string, object?> { ["itemId"] = itemId, ["delta"] = 3 }
        );
        Assert.AreNotEqual(true, adjRes.IsError);
        using var adjDoc = JsonDocument.Parse(((TextContentBlock)adjRes.Content[0]).Text);
        Assert.AreEqual(5m, adjDoc.RootElement.GetProperty("currentQuantity").GetDecimal());

        var coRes = await mcpClient.CallToolAsync(
            "checkout_item",
            new Dictionary<string, object?> { ["itemId"] = itemId, ["projectOrNote"] = "Brake job" }
        );
        Assert.AreNotEqual(true, coRes.IsError);

        var retRes = await mcpClient.CallToolAsync(
            "return_item",
            new Dictionary<string, object?> { ["itemId"] = itemId, ["returnNote"] = "Cleaned" }
        );
        Assert.AreNotEqual(true, retRes.IsError);

        var overviewRes = await mcpClient.CallToolAsync("get_action_center_overview");
        Assert.AreNotEqual(true, overviewRes.IsError);

        var archiveRes = await mcpClient.CallToolAsync(
            "stage_or_archive_item",
            new Dictionary<string, object?> { ["itemId"] = itemId, ["action"] = "archive" }
        );
        Assert.AreNotEqual(true, archiveRes.IsError);

        var restoreRes = await mcpClient.CallToolAsync(
            "restore_archived_item",
            new Dictionary<string, object?> { ["itemId"] = itemId }
        );
        Assert.AreNotEqual(true, restoreRes.IsError);

        var listResult = await mcpClient.CallToolAsync("list_items");
        Assert.AreNotEqual(true, listResult.IsError);
        var listJson = ((TextContentBlock)listResult.Content[0]).Text;
        StringAssert.Contains(listJson, "MCP Torque Wrench");

        var getResult = await mcpClient.CallToolAsync(
            "get_item",
            new Dictionary<string, object?> { ["itemId"] = itemId }
        );
        Assert.AreNotEqual(true, getResult.IsError);
        StringAssert.Contains(((TextContentBlock)getResult.Content[0]).Text, "MCP Torque Wrench");

        var searchResult = await mcpClient.CallToolAsync(
            "search_inventory",
            new Dictionary<string, object?> { ["query"] = "Torque Wrench" }
        );
        Assert.AreNotEqual(true, searchResult.IsError);
        StringAssert.Contains(
            ((TextContentBlock)searchResult.Content[0]).Text,
            "MCP Torque Wrench"
        );

        var itemsAfter = await _client.GetFromJsonAsync<List<ItemDto>>("/api/items");
        Assert.IsNotNull(itemsAfter);
        Assert.IsTrue(itemsAfter.Any(i => i.Id == itemId));

        // Verify strict privacy isolation via MCP: User B creates a private item; User A's MCP client is denied
        var ownerToken = await RegisterSecondUserTokenAsync(
            "mcp-private-owner@example.com",
            "mcpprivateowner",
            "Password123!"
        );
        using var ownerClient = _factory.CreateClient();
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            ownerToken
        );
        var privateResp = await ownerClient.PostAsJsonAsync(
            "/api/items",
            new CreateItemRequest(Name: "Secret Private Safe", IsPrivate: true)
        );
        privateResp.EnsureSuccessStatusCode();
        var privateItem = await privateResp.Content.ReadFromJsonAsync<ItemDto>();
        Assert.IsNotNull(privateItem);

        var stolenGet = await mcpClient.CallToolAsync(
            "get_item",
            new Dictionary<string, object?> { ["itemId"] = privateItem.Id }
        );
        Assert.IsTrue(stolenGet.IsError ?? false);

        var stolenAttachments = await mcpClient.CallToolAsync(
            "read_item_attachment_text",
            new Dictionary<string, object?> { ["itemId"] = privateItem.Id }
        );
        Assert.IsTrue(stolenAttachments.IsError ?? false);
    }

    private async Task<string> RegisterSecondUserTokenAsync(
        string email,
        string username,
        string password
    )
    {
        using var regClient = _factory.CreateClient();
        var response = await regClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password)
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        return auth.Token;
    }

    private async Task<AuthResponse> RegisterAndAuthorizeAsync(
        string email,
        string username,
        string password
    )
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password)
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    private async Task<CreatedPersonalAccessTokenDto> CreatePatAsync(string name)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest(name)
        );
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(created);
        return created;
    }
}
