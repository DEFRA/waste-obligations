using System.Text.Json;

namespace Defra.WasteObligations.Api.Consumers;

public sealed record AnalyticsEventEnvelope
{
    public string? EventId { get; init; }
    public string? EntityId { get; init; }
    public string? Entity { get; init; }
    public string? CorrelationId { get; init; }
    public JsonElement After { get; init; }
}
