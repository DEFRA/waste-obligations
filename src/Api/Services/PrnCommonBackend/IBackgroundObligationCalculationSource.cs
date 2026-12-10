namespace Defra.WasteObligations.Api.Services.PrnCommonBackend;

public interface IBackgroundObligationCalculationSource
{
    Task<IReadOnlyList<ObligationCalculationResponse>> ReadObligationCalculations(
        Guid organisationId,
        int year,
        CancellationToken cancellationToken
    );
}
