namespace Defra.WasteObligations.Api.Services.PrnCommonBackend;

public interface IPrnCommonBackendService : IOrganisationObligationSource
{
    Task<IReadOnlyList<ObligationCalculationResponse>> ReadObligationCalculations(
        Guid organisationId,
        int year,
        CancellationToken cancellationToken
    );

    Task<PrnData?> ReadPrn(Guid organisationId, string prnId, CancellationToken cancellationToken);

    IAsyncEnumerable<object?[]> ExportPrns(
        Guid organisationId,
        int year,
        PrnExportProjection projection,
        CancellationToken cancellationToken
    );

    Task<PrnSearchResponse> SearchPrns(
        Guid organisationId,
        PrnSearchRequest search,
        CancellationToken cancellationToken
    );

    Task<PrnStatusUpdateResult> UpdatePrnStatus(
        Guid organisationId,
        Guid userId,
        string prnId,
        string status,
        int? obligationYear,
        CancellationToken cancellationToken
    );

    Task<PrnStatusUpdateResult> UpdatePrnStatuses(
        Guid organisationId,
        Guid userId,
        IReadOnlyCollection<Guid> prnIds,
        string status,
        int? obligationYear,
        PrnStatusUpdateOptions options,
        CancellationToken cancellationToken
    );
}
