namespace App.Core.Intake;

public enum VisionScanMode
{
    BinScan = 0,
    ReceiptScan = 1,
    NameplateScan = 2,
}

public sealed record VisionDetectedItemDto(
    string Name,
    decimal SuggestedQuantity = 1m,
    string? Unit = null,
    string? Brand = null,
    string? ModelNumber = null,
    string? SerialNumber = null,
    string? BarcodeNumber = null,
    string? SuggestedCategory = null,
    string? Description = null,
    string? Retailer = null,
    DateTimeOffset? PurchaseDate = null,
    decimal? PurchasePrice = null,
    double Confidence = 0.9
);

public sealed record VisionScanResponseDto(
    bool Enabled,
    string Provider,
    VisionScanMode Mode,
    IReadOnlyList<VisionDetectedItemDto> Items,
    string? Message = null
);

public sealed record VisionStatusDto(
    bool Enabled,
    string Provider,
    string? Model = null,
    string? Message = null
);
