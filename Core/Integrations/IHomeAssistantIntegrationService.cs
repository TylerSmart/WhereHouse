namespace App.Core.Integrations;

public interface IHomeAssistantIntegrationService
{
    Task<HomeAssistantSummaryDto> GetSummaryAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );
}
