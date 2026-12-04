namespace App.Client.E2ETests;

[TestClass]
public sealed class ClientSmokeTests : WhereHouseE2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task CanLoadIndexHtml()
    {
        Assert.IsFalse(string.IsNullOrEmpty(ServerUrl));

        await Page.GotoAsync(ServerUrl);
        var title = await Page.TitleAsync();
        Assert.IsFalse(string.IsNullOrWhiteSpace(title));
    }
}
