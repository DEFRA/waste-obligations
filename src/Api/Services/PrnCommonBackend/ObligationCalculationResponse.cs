using System.Text.Json.Serialization;

namespace Defra.WasteObligations.Api.Services.PrnCommonBackend;

public class ObligationCalculationResponse
{
    [JsonPropertyName("submitterId")]
    public Guid SubmitterId { get; init; }

    [JsonPropertyName("submitterType")]
    public required string SubmitterType { get; init; }

    [JsonPropertyName("organisationId")]
    public Guid OrganisationId { get; init; }

    [JsonPropertyName("year")]
    public int Year { get; init; }

    [JsonPropertyName("materialCode")]
    public required string MaterialCode { get; init; }

    [JsonPropertyName("tonnage")]
    public int Tonnage { get; init; }

    [JsonPropertyName("materialObligationValue")]
    public int MaterialObligationValue { get; init; }

    [JsonPropertyName("calculatedOn")]
    public DateTime CalculatedOn { get; init; }
}
