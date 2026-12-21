using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Telemetry;

namespace Defra.WasteObligations.Api.Utils.Http;

public static class HttpClientBuilderExtensions
{
    public static IHttpClientBuilder AddCorrelationIdHandler(this IHttpClientBuilder httpClientBuilder)
    {
        httpClientBuilder.Services.AddTransient<CorrelationIdHandler>();

        return httpClientBuilder.AddHttpMessageHandler<CorrelationIdHandler>();
    }

    public static IHttpClientBuilder AddResiliencePipeline(
        this IHttpClientBuilder httpClientBuilder,
        bool addResiliencePipeline,
        string name,
        bool retryUnsafeHttpMethods = false
    )
    {
        if (addResiliencePipeline)
        {
            httpClientBuilder.AddResilienceHandler(
                name,
                (builder, context) =>
                {
                    var options = context.GetOptions<HttpResilienceOptions>(name);
                    var telemetry = new TelemetryOptions(context.GetOptions<TelemetryOptions>())
                    {
                        SeverityProvider = args =>
                            args.Event.EventName switch
                            {
                                "OnRetry" => options.OnRetrySeverity,
                                "OnTimeout" when args.Source.StrategyName == options.AttemptTimeout.Name =>
                                    options.OnAttemptTimeoutSeverity,
                                _ => args.Event.Severity,
                            },
                    };

                    if (retryUnsafeHttpMethods)
                    {
                        options.Retry.ShouldHandle = static args =>
                            ValueTask.FromResult(HttpClientResiliencePredicates.IsTransient(args.Outcome));
                    }

                    builder
                        .ConfigureTelemetry(telemetry)
                        .AddTimeout(options.TotalRequestTimeout)
                        .AddRetry(options.Retry)
                        .AddTimeout(options.AttemptTimeout);
                }
            );
        }

        return httpClientBuilder;
    }
}
