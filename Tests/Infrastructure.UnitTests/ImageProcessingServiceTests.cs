using System.Text;
using App.Infrastructure.Storage;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace App.Infrastructure.UnitTests;

#pragma warning disable MSTEST0037

[TestClass]
public sealed class ImageProcessingServiceTests
{
    private readonly ImageProcessingService _service = new();

    private static byte[] CreateSamplePng(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(42, 128, 220, 255));
        using var ms = new MemoryStream();
        image.SaveAsPng(ms);
        return ms.ToArray();
    }

    [TestMethod]
    public async Task TryGenerateThumbnailAsync_ResizesLargeImageToMaxDimensionWebp()
    {
        var pngBytes = CreateSamplePng(800, 600);

        var result = await _service.TryGenerateThumbnailAsync(pngBytes, "image/png", 400);

        Assert.IsNotNull(result);
        Assert.AreEqual("image/webp", result.ContentType);
        Assert.AreEqual(".webp", result.FileExtension);
        Assert.IsGreaterThan(12, result.Bytes.Length);
        Assert.AreEqual("RIFF", Encoding.ASCII.GetString(result.Bytes, 0, 4));
        Assert.AreEqual("WEBP", Encoding.ASCII.GetString(result.Bytes, 8, 4));

        using var thumbImage = Image.Load(result.Bytes);
        Assert.IsLessThanOrEqualTo(400, thumbImage.Width);
        Assert.IsLessThanOrEqualTo(400, thumbImage.Height);
    }

    [TestMethod]
    public async Task TryGenerateThumbnailAsync_PreservesSmallImageDimensions()
    {
        var pngBytes = CreateSamplePng(120, 80);

        var result = await _service.TryGenerateThumbnailAsync(pngBytes, "image/png", 400);

        Assert.IsNotNull(result);
        using var thumbImage = Image.Load(result.Bytes);
        Assert.AreEqual(120, thumbImage.Width);
        Assert.AreEqual(80, thumbImage.Height);
    }

    [TestMethod]
    public async Task TryGenerateThumbnailAsync_NonImageContentTypeOrCorruptBytes_ReturnsNullGracefully()
    {
        var textResult = await _service.TryGenerateThumbnailAsync(
            "Hello PDF"u8.ToArray(),
            "application/pdf"
        );
        Assert.IsNull(textResult);

        var corruptResult = await _service.TryGenerateThumbnailAsync(
            "not-valid-image-bytes"u8.ToArray(),
            "image/png"
        );
        Assert.IsNull(corruptResult);

        var emptyResult = await _service.TryGenerateThumbnailAsync(
            ReadOnlyMemory<byte>.Empty,
            "image/png"
        );
        Assert.IsNull(emptyResult);
    }
}
