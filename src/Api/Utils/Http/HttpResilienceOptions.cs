using Microsoft.Extensions.Http.Resilience;
using Polly.Telemetry;

namespace Defra.WasteObligations.Api.Utils.Http;

public sealed class HttpResilienceOptions : HttpStandardResilienceOptions
{
    // ExecutionAttempt already reports each handled failure and whether retries are exhausted.
    public ResilienceEventSeverity OnRetrySeverity { get; set; } = ResilienceEventSeverity.None;

    public ResilienceEventSeverity OnAttemptTimeoutSeverity { get; set; } = ResilienceEventSeverity.None;
}
