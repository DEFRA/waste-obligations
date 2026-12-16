using Defra.WasteObligations.Api.Consumers;

namespace Defra.WasteObligations.Api.Services.PrnCommonBackend;

public interface IBackgroundObligationCalculationClient
{
    Task<IReadOnlyList<ObligationCalculationResponse>> ReadObligationCalculations(
        Guid organisationId,
        int year,
        CancellationToken cancellationToken
    );

    Task SendObligationCalculation(ObligationCalculationPayload calculation, CancellationToken cancellationToken);
}
