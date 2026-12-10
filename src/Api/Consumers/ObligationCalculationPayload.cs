using Defra.WasteObligations.Api.Data.Entities;

namespace Defra.WasteObligations.Api.Consumers;

public sealed record ObligationCalculationPayload
{
    public required string Id { get; init; }
    public required int Version { get; init; }
    public required string SchemaVersion { get; init; }
    public required Guid SubmitterOrganisationId { get; init; }
    public required ObligationSubmitterType SubmitterType { get; init; }
    public required int ObligationYear { get; init; }
    public required DateTimeOffset CalculatedOn { get; init; }
    public required IReadOnlyList<ProducerObligationCalculation> Producers { get; init; }
}
