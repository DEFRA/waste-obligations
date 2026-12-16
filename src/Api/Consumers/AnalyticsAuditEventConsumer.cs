using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Amazon.SQS;
using Amazon.SQS.Model;
using Defra.WasteObligations.Api.Services.ObligationCalculations;
using Defra.WasteObligations.Api.Services.PrnCommonBackend;
using Defra.WasteObligations.Api.Utils.Metrics;
using Defra.WasteObligations.AuditEvents.Analytics;
using Defra.WasteObligations.AuditEvents.Logging;
using Microsoft.Extensions.Options;

namespace Defra.WasteObligations.Api.Consumers;

public class AnalyticsAuditEventConsumer(
    IAmazonSQS sqsClient,
    IBackgroundObligationCalculationService obligationCalculationService,
    IObligationComparisonMetrics comparisonMetrics,
    IOptions<AnalyticsAuditEventConsumerOptions> options,
    ILogger<AnalyticsAuditEventConsumer> logger
) : BackgroundService
{
    private const string ContentEncodingHeader = "Content-Encoding";
    private const string GzipBase64ContentEncoding = "gzip+base64";
    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.ProcessingEnabled)
        {
            logger.LogWarning("Analytics audit event consumption is off");

            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);

            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var response = await sqsClient.ReceiveMessageAsync(
                    new ReceiveMessageRequest
                    {
                        QueueUrl = options.Value.QueueUrl,
                        MaxNumberOfMessages = options.Value.BatchSize,
                        MessageAttributeNames = ["All"],
                        WaitTimeSeconds = options.Value.WaitTimeSeconds,
                    },
                    stoppingToken
                );

                if (response.Messages is not null)
                {
                    foreach (var message in response.Messages)
                    {
                        await HandleMessage(message, stoppingToken);
                        await sqsClient.DeleteMessageAsync(
                            options.Value.QueueUrl,
                            message.ReceiptHandle,
                            stoppingToken
                        );
                    }
                }
            }
            catch (Exception exception)
                when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Analytics audit event consumption failed");
            }

            await Delay(stoppingToken);
        }
    }

    private async Task HandleMessage(Message message, CancellationToken cancellationToken)
    {
        var analyticsEvent =
            JsonSerializer.Deserialize<AnalyticsEventEnvelope>(ReadBody(message), s_jsonOptions)
            ?? throw new JsonException("Analytics event is null.");

        if (analyticsEvent.Entity == AnalyticsEntityNames.ObligationCalculation)
        {
            await HandleObligationCalculation(analyticsEvent, cancellationToken);
        }

        logger.LogInformation(
            "Consumed analytics audit event {EventId} for {EntityId}",
            analyticsEvent.EventId,
            analyticsEvent.EntityId
        );
    }

    private async Task HandleObligationCalculation(
        AnalyticsEventEnvelope analyticsEvent,
        CancellationToken cancellationToken
    )
    {
        var calculation =
            analyticsEvent.After.Deserialize<ObligationCalculationPayload>(s_jsonOptions)
            ?? throw new JsonException("Obligation calculation is null.");
        if (calculation.SubmitterOrganisationId == Guid.Empty)
            throw new JsonException("Obligation calculation submitter organisation ID is empty.");

        using var correlationScope = CorrelationContext.Begin(logger, analyticsEvent.CorrelationId);
        await CompareWithAzure(calculation, cancellationToken);
        await obligationCalculationService.SendObligationCalculation(calculation, cancellationToken);
    }

    private async Task CompareWithAzure(ObligationCalculationPayload calculation, CancellationToken cancellationToken)
    {
        var hasRetainedEvents = false;
        var submitterType = calculation.SubmitterType;
        try
        {
            hasRetainedEvents = calculation.Producers.Any(x => x.Events.Count > 0);
            var legacyCalculations = await obligationCalculationService.ReadObligationCalculations(
                calculation.SubmitterOrganisationId,
                calculation.ObligationYear,
                cancellationToken
            );
            var latestAzureCalculatedOn = legacyCalculations.Max(x => (DateTime?)x.CalculatedOn);
            var comparisons = ObligationComparison.Compare(calculation, legacyCalculations);
            foreach (var comparison in comparisons.Where(x => x.CurrentTonnes != x.LegacyTonnes))
            {
                logger.LogInformation(
                    "Obligation calculation difference for submitter {SubmitterId}, year {ObligationYear}, version {CalculationVersion}, material {MaterialCode}: CDP {CurrentTonnes}, Azure {LegacyTonnes}; CDP calculated {CdpCalculatedOn:O}, latest Azure calculated {AzureCalculatedOn:O}",
                    calculation.SubmitterOrganisationId,
                    calculation.ObligationYear,
                    calculation.Version,
                    comparison.MaterialCode,
                    comparison.CurrentTonnes,
                    comparison.LegacyTonnes,
                    calculation.CalculatedOn,
                    latestAzureCalculatedOn
                );
            }

            var incomplete =
                comparisons.Count == 0 || comparisons.Any(x => x.CurrentTonnes is null || x.LegacyTonnes is null);
            if (incomplete)
            {
                comparisonMetrics.RecordIncompleteReason(ObligationComparisonIncompleteReason.MissingMaterialData);
                logger.LogInformation(
                    "Obligation calculation comparison incomplete for submitter {SubmitterId}, year {ObligationYear}, version {CalculationVersion}; CDP calculated {CdpCalculatedOn:O}, latest Azure calculated {AzureCalculatedOn:O}",
                    calculation.SubmitterOrganisationId,
                    calculation.ObligationYear,
                    calculation.Version,
                    calculation.CalculatedOn,
                    latestAzureCalculatedOn
                );
            }

            var outcome = comparisons.Any(x => x.CurrentTonnes != x.LegacyTonnes)
                ? ObligationComparisonOutcome.Different
                : ObligationComparisonOutcome.Matching;
            if (incomplete)
                outcome = ObligationComparisonOutcome.Incomplete;
            comparisonMetrics.Record(outcome, hasRetainedEvents, submitterType);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            comparisonMetrics.Record(ObligationComparisonOutcome.Incomplete, hasRetainedEvents, submitterType);
            comparisonMetrics.RecordIncompleteReason(ObligationComparisonIncompleteReason.ProcessingFailure);
            logger.LogWarning(
                exception,
                "Azure comparison failed for submitter {SubmitterId}, year {ObligationYear}, version {CalculationVersion}. Sending calculation to PRN Common Backend",
                calculation.SubmitterOrganisationId,
                calculation.ObligationYear,
                calculation.Version
            );
        }
    }

    private Task Delay(CancellationToken cancellationToken) =>
        Task.Delay(TimeSpan.FromSeconds(options.Value.PollIntervalSeconds), cancellationToken);

    private static string ReadBody(Message message)
    {
        if (
            message.MessageAttributes is null
            || !message.MessageAttributes.TryGetValue(ContentEncodingHeader, out var contentEncoding)
            || contentEncoding.StringValue is null
        )
        {
            return message.Body;
        }

        if (contentEncoding.StringValue != GzipBase64ContentEncoding)
        {
            throw new InvalidOperationException(
                $"Analytics audit event message content encoding '{contentEncoding.StringValue}' is not supported."
            );
        }

        var bytes = Convert.FromBase64String(message.Body);
        using var input = new MemoryStream(bytes);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);

        return reader.ReadToEnd();
    }
}
