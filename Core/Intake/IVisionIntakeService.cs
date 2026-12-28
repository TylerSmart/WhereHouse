namespace App.Core.Intake;

public interface IVisionIntakeService
{
    VisionStatusDto GetStatus();

    Task<VisionScanResponseDto> AnalyzeImageAsync(
        ReadOnlyMemory<byte> imageBytes,
        string contentType,
        VisionScanMode mode,
        CancellationToken cancellationToken = default
    );
}
