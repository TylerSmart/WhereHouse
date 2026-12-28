namespace App.Core.Portability;

public interface IDataPortabilityService
{
    Task<WhereHouseExportBundleDto> ExportJsonBundleAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<string> ExportCsvAsync(
        Guid userId,
        PortabilityEntityType entityType,
        CancellationToken cancellationToken = default
    );

    Task<FullBackupArchiveResult> ExportFullBackupZipAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<ImportResultDto> ImportJsonBundleAsync(
        Guid userId,
        JsonImportRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ImportResultDto> ImportCsvAsync(
        Guid userId,
        CsvImportRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ImportResultDto> ImportFullBackupZipAsync(
        Guid userId,
        Stream zipStream,
        bool dryRun = true,
        bool updateExisting = true,
        CancellationToken cancellationToken = default
    );
}
