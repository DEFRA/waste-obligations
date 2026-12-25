using System.Net;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Services.WasteOrganisations;
using Defra.WasteObligations.Api.Services.WastePackaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Polly.Timeout;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;

namespace Defra.WasteObligations.Api.Tests.Utils.Http;

public class HttpResilienceLoggingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecoveringRequest_LogsOneWarningAndNoDuplicateEvents(bool timeout)
    {
        var sink = new RecordingSink();
        using var provider = CreateProvider(sink, new TestHandler(timeout, true));
        using var client = provider
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(nameof(IWastePackagingService));

        using var response = await client.GetAsync("/", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        sink.Failures.Should().Equal(LogEventLevel.Warning);
        sink.ResilienceEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExhaustedRetries_LogOnlyOneErrorAfterTwoWarnings(bool timeout)
    {
        var sink = new RecordingSink();
        using var provider = CreateProvider(sink, new TestHandler(timeout, false));
        using var client = provider
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(nameof(IWastePackagingService));

        var act = () => client.GetAsync("/", TestContext.Current.CancellationToken);
        if (timeout)
        {
            await act.Should().ThrowAsync<TimeoutRejectedException>();
        }
        else
        {
            using var response = await act();
            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }

        sink.Failures.Should().Equal(LogEventLevel.Warning, LogEventLevel.Warning, LogEventLevel.Error);
        sink.ResilienceEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task TotalTimeout_StillLogsAnError()
    {
        var sink = new RecordingSink();
        using var provider = CreateProvider(sink, new TestHandler(true, false), totalTimeout: true);
        using var client = provider
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(nameof(IWastePackagingService));

        var act = () => client.GetAsync("/", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<TimeoutRejectedException>();
        sink.Failures.Should().Equal(LogEventLevel.Error);
        sink.ResilienceEvents.Should()
            .ContainSingle()
            .Which.RenderMessage()
            .Should()
            .Contain("Standard-TotalRequestTimeout");
    }

    [Fact]
    public async Task SeverityOverrides_ApplyOnlyToTheConfiguredIntegration()
    {
        var sink = new RecordingSink();
        using var provider = CreateProvider(sink, new TestHandler(true, true));
        var factory = provider.GetRequiredService<IHttpClientFactory>();
        using var organisations = factory.CreateClient(nameof(IOrganisationEligibilitySource));
        using var packaging = factory.CreateClient(nameof(IWastePackagingService));

        using var first = await organisations.GetAsync("/", TestContext.Current.CancellationToken);
        using var second = await packaging.GetAsync("/", TestContext.Current.CancellationToken);

        sink.ResilienceEvents.Select(x => x.Level).Should().Equal(LogEventLevel.Debug, LogEventLevel.Information);
        sink.Failures.Should().Equal(LogEventLevel.Warning, LogEventLevel.Warning);
    }

    private static ServiceProvider CreateProvider(RecordingSink sink, TestHandler handler, bool totalTimeout = false)
    {
        var settings = new Dictionary<string, string?>
        {
            ["WasteOrganisations:OnAttemptTimeoutSeverity"] = "Debug",
            ["WasteOrganisations:OnRetrySeverity"] = "Information",
        };
        foreach (var name in new[] { "WastePackaging", "WasteOrganisations" })
        {
            settings[$"{name}:BaseAddress"] = "https://example.test/";
            settings[$"{name}:ClientId"] = "client";
            settings[$"{name}:ClientSecret"] = "secret";
            settings[$"{name}:Retry:MaxRetryAttempts"] = "2";
            settings[$"{name}:Retry:Delay"] = "00:00:00";
            settings[$"{name}:AttemptTimeout:Timeout"] = totalTimeout ? "00:00:05" : "00:00:00.05";
            settings[$"{name}:TotalRequestTimeout:Timeout"] = totalTimeout ? "00:00:00.05" : "00:00:10";
        }

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddSingleton<ILoggerFactory>(_ => new SerilogLoggerFactory(
            new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger(),
            dispose: true
        ));
        services.AddWastePackagingService();
        services.AddWasteOrganisationsService();
        services.AddHttpClient(nameof(IWastePackagingService)).ConfigurePrimaryHttpMessageHandler(() => handler);
        services
            .AddHttpClient(nameof(IOrganisationEligibilitySource))
            .ConfigurePrimaryHttpMessageHandler(() => new TestHandler(true, true));

        return services.BuildServiceProvider();
    }

    private sealed class RecordingSink : ILogEventSink
    {
        private readonly List<LogEvent> _events = [];
        public IEnumerable<LogEventLevel> Failures =>
            _events.Where(x => x.Level >= LogEventLevel.Warning).Select(x => x.Level);
        public IEnumerable<LogEvent> ResilienceEvents => _events.Where(x => x.Properties.ContainsKey("EventName"));

        public void Emit(LogEvent logEvent) => _events.Add(logEvent);
    }

    private sealed class TestHandler(bool timeout, bool recover) : HttpMessageHandler
    {
        private int _attempts;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (++_attempts > 1 && recover)
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (timeout)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }
}
