using App.Core.Intake;
using App.Infrastructure.Intake;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.UnitTests;

#pragma warning disable MSTEST0037

[TestClass]
public sealed class VisionIntakeServiceTests
{
    [TestMethod]
    public async Task AnalyzeImageAsync_WhenDisabled_ReturnsDisabledMessageGracefully()
    {
        using var http = new HttpClient();
        var service = new VisionIntakeService(
            http,
            Options.Create(new AiVisionOptions { Provider = "Disabled" })
        );

        var status = service.GetStatus();
        Assert.IsFalse(status.Enabled);
        Assert.AreEqual("Disabled", status.Provider);

        var result = await service.AnalyzeImageAsync(
            new byte[] { 1, 2, 3 },
            "image/jpeg",
            VisionScanMode.BinScan
        );
        Assert.IsFalse(result.Enabled);
        Assert.HasCount(0, result.Items);
        Assert.IsFalse(string.IsNullOrWhiteSpace(result.Message));
    }

    [TestMethod]
    public async Task AnalyzeImageAsync_WhenMock_ReturnsStructuredItemsPerMode()
    {
        using var http = new HttpClient();
        var service = new VisionIntakeService(
            http,
            Options.Create(new AiVisionOptions { Provider = "Mock" })
        );

        Assert.IsTrue(service.GetStatus().Enabled);

        var binRes = await service.AnalyzeImageAsync(
            new byte[] { 1, 2, 3 },
            "image/jpeg",
            VisionScanMode.BinScan
        );
        Assert.IsTrue(binRes.Enabled);
        Assert.AreEqual("Mock", binRes.Provider);
        Assert.IsGreaterThanOrEqualTo(2, binRes.Items.Count);

        var receiptRes = await service.AnalyzeImageAsync(
            new byte[] { 1, 2, 3 },
            "image/png",
            VisionScanMode.ReceiptScan
        );
        Assert.HasCount(1, receiptRes.Items);
        Assert.AreEqual("Home Depot", receiptRes.Items[0].Retailer);
        Assert.AreEqual(149.00m, receiptRes.Items[0].PurchasePrice);

        var plateRes = await service.AnalyzeImageAsync(
            new byte[] { 1, 2, 3 },
            "image/png",
            VisionScanMode.NameplateScan
        );
        Assert.HasCount(1, plateRes.Items);
        Assert.AreEqual("MK-88342019", plateRes.Items[0].SerialNumber);
    }
}
