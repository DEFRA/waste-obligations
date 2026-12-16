using System.IO.Compression;
using System.Text;
using Amazon.SQS;
using Amazon.SQS.Model;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Consumers;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services.PrnCommonBackend;
using Defra.WasteObligations.Api.Utils.Metrics;
using Defra.WasteObligations.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.Core;

namespace Defra.WasteObligations.Api.Tests.Consumers;

public class AnalyticsAuditEventConsumerTests
{
    [Fact]
    public async Task Start_WhenDifferenceAndMissingMaterial_RecordsIncompleteAndLogsCalculationTimes()
    {
        var organisationId = Guid.NewGuid();
        var metrics = Substitute.For<IObligationComparisonMetrics>();
        var service = Substitute.For<IBackgroundObligationCalculationService>();
        service
            .ReadObligationCalculations(organisationId, 2026, Arg.Any<CancellationToken>())
            .Returns(
                new List<ObligationCalculationResponse>
                {
                    new()
                    {
                        MaterialCode = "PL",
                        SubmitterType = "ComplianceScheme",
                        MaterialObligationValue = 4,
                        CalculatedOn = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                    },
                    new()
                    {
                        MaterialCode = "ST",
                        SubmitterType = "ComplianceScheme",
                        MaterialObligationValue = 2,
                        CalculatedOn = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc),
                    },
                }
            );
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(MessageThenWait(CreateMessage(CalculationBody(organisationId, 2026))));
        var deleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sqsClient
            .DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>())
            .Returns(new DeleteMessageResponse())
            .AndDoes(_ => deleted.TrySetResult());
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger, service: service, metrics: metrics);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await deleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await subject.StopAsync(TestContext.Current.CancellationToken);

        metrics
            .Received(1)
            .Record(ObligationComparisonOutcome.Incomplete, false, ObligationSubmitterType.ComplianceScheme);
        metrics.Received(1).RecordIncompleteReason(ObligationComparisonIncompleteReason.MissingMaterialData);
        var comparisonLogs = logger
            .Messages.Where(x =>
                x.Contains("Obligation calculation difference")
                || x.Contains("Obligation calculation comparison incomplete")
            )
            .ToList();
        comparisonLogs.Should().HaveCount(3);
        comparisonLogs
            .Should()
            .OnlyContain(x => x.Contains("2026-01-02T03:04:05") && x.Contains("2026-01-03T00:00:00"));
    }

    [Theory]
    [InlineData(5, false, ObligationComparisonOutcome.Matching)]
    [InlineData(4, true, ObligationComparisonOutcome.Different)]
    [InlineData(-1, false, ObligationComparisonOutcome.Incomplete)]
    public async Task Start_RecordsComparisonOutcome(
        int legacyTonnes,
        bool hasEvents,
        ObligationComparisonOutcome expected
    )
    {
        var organisationId = Guid.NewGuid();
        var service = Substitute.For<IBackgroundObligationCalculationService>();
        var records =
            legacyTonnes < 0
                ? new List<ObligationCalculationResponse>()
                :
                [
                    new()
                    {
                        MaterialCode = "PL",
                        SubmitterType = "ComplianceScheme",
                        MaterialObligationValue = legacyTonnes,
                    },
                ];
        service.ReadObligationCalculations(organisationId, 2026, Arg.Any<CancellationToken>()).Returns(records);
        var metrics = Substitute.For<IObligationComparisonMetrics>();
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(MessageThenWait(CreateMessage(CalculationBody(organisationId, 2026, hasEvents))));
        var deleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sqsClient
            .DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>())
            .Returns(new DeleteMessageResponse())
            .AndDoes(_ => deleted.TrySetResult());
        var subject = CreateSubject(
            sqsClient,
            new RecordingLogger<AnalyticsAuditEventConsumer>(),
            service: service,
            metrics: metrics
        );

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await deleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await subject.StopAsync(TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            service.ReadObligationCalculations(organisationId, 2026, Arg.Any<CancellationToken>());
            metrics.Record(expected, hasEvents, ObligationSubmitterType.ComplianceScheme);
            service.SendObligationCalculation(
                Arg.Is<ObligationCalculationPayload>(x =>
                    x.SubmitterOrganisationId == organisationId && x.ObligationYear == 2026
                ),
                Arg.Any<CancellationToken>()
            );
            sqsClient.DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Start_WhenCalculationsDiffer_LogsMaterialValues()
    {
        var organisationId = Guid.NewGuid();
        var service = Substitute.For<IBackgroundObligationCalculationService>();
        service
            .ReadObligationCalculations(organisationId, 2026, Arg.Any<CancellationToken>())
            .Returns(
                new List<ObligationCalculationResponse>
                {
                    new()
                    {
                        MaterialCode = "PL",
                        SubmitterType = "ComplianceScheme",
                        MaterialObligationValue = 4,
                    },
                }
            );
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(MessageThenWait(CreateMessage(CalculationBody(organisationId, 2026))));
        var deleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sqsClient
            .DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>())
            .Returns(new DeleteMessageResponse())
            .AndDoes(_ => deleted.TrySetResult());
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger, service: service);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await deleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await subject.StopAsync(TestContext.Current.CancellationToken);

        logger
            .Messages.Should()
            .Contain(x => x.Contains("material PL: CDP 5, Azure 4") && x.Contains(organisationId.ToString()));
    }

    [Fact]
    public async Task Start_WhenCalculationPayloadIsIncomplete_DoesNotCallPrnOrDeleteMessage()
    {
        var metrics = Substitute.For<IObligationComparisonMetrics>();
        var service = Substitute.For<IBackgroundObligationCalculationService>();
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(MessageThenWait(CreateMessage("""{"entity":"obligation_calculation","after":{}}""")));
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger, service: service, metrics: metrics);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await WaitForLog(logger, "Analytics audit event consumption failed");
        await subject.StopAsync(TestContext.Current.CancellationToken);

        metrics.DidNotReceiveWithAnyArgs().Record(default, default, default);
        await service
            .DidNotReceive()
            .ReadObligationCalculations(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await sqsClient
            .DidNotReceive()
            .DeleteMessageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_WhenCalculationReceived_ReadsPrnBeforeDeletingMessage()
    {
        var organisationId = Guid.NewGuid();
        const int year = 2026;
        var service = Substitute.For<IBackgroundObligationCalculationService>();
        var lookup = new TaskCompletionSource<IReadOnlyList<ObligationCalculationResponse>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service
            .ReadObligationCalculations(organisationId, year, Arg.Any<CancellationToken>())
            .Returns(lookup.Task)
            .AndDoes(_ => called.TrySetResult());
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(MessageThenWait(CreateMessage(CalculationBody(organisationId, year))));
        var deleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sqsClient
            .DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>())
            .Returns(new DeleteMessageResponse())
            .AndDoes(_ => deleted.TrySetResult());
        var subject = CreateSubject(sqsClient, new RecordingLogger<AnalyticsAuditEventConsumer>(), service: service);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await called.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await sqsClient
            .DidNotReceive()
            .DeleteMessageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        lookup.SetResult([]);
        await deleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await subject.StopAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_WhenPrnLookupFails_RecordsIncompleteComparisonAndSendsBeforeDeletingMessage(bool timeout)
    {
        var metrics = Substitute.For<IObligationComparisonMetrics>();
        var service = Substitute.For<IBackgroundObligationCalculationService>();
        service
            .ReadObligationCalculations(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromException<IReadOnlyList<ObligationCalculationResponse>>(
                    timeout ? new TaskCanceledException() : new HttpRequestException()
                )
            );
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(MessageThenWait(CreateMessage(CalculationBody(Guid.NewGuid(), 2026))));
        var deleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sqsClient
            .DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>())
            .Returns(new DeleteMessageResponse())
            .AndDoes(_ => deleted.TrySetResult());
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger, service: service, metrics: metrics);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await deleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await subject.StopAsync(TestContext.Current.CancellationToken);

        metrics
            .Received(1)
            .Record(ObligationComparisonOutcome.Incomplete, false, ObligationSubmitterType.ComplianceScheme);
        metrics.Received(1).RecordIncompleteReason(ObligationComparisonIncompleteReason.ProcessingFailure);
        logger.Messages.Should().Contain(x => x.Contains("Azure comparison failed"));
        Received.InOrder(() =>
        {
            service.SendObligationCalculation(Arg.Any<ObligationCalculationPayload>(), Arg.Any<CancellationToken>());
            sqsClient.DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_WhenSendFails_LogsAndKeepsMessageWithoutRecordingAnotherComparison(bool timeout)
    {
        var metrics = Substitute.For<IObligationComparisonMetrics>();
        var service = Substitute.For<IBackgroundObligationCalculationService>();
        service
            .ReadObligationCalculations(Arg.Any<Guid>(), 2026, Arg.Any<CancellationToken>())
            .Returns([
                new ObligationCalculationResponse
                {
                    MaterialCode = "PL",
                    SubmitterType = "ComplianceScheme",
                    MaterialObligationValue = 5,
                },
            ]);
        service
            .SendObligationCalculation(Arg.Any<ObligationCalculationPayload>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(timeout ? new TaskCanceledException() : new HttpRequestException()));
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(MessageThenWait(CreateMessage(CalculationBody(Guid.NewGuid(), 2026))));
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger, service: service, metrics: metrics);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await WaitForLog(logger, "Analytics audit event consumption failed");
        await subject.StopAsync(TestContext.Current.CancellationToken);

        metrics
            .Received(1)
            .Record(ObligationComparisonOutcome.Matching, false, ObligationSubmitterType.ComplianceScheme);
        metrics.DidNotReceive().RecordIncompleteReason(Arg.Any<ObligationComparisonIncompleteReason>());
        await sqsClient
            .DidNotReceive()
            .DeleteMessageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private const string EntityId = "cdec_65f1f6570bb08052a8a27b01";
    private const string EventId = "01JZ8RXBMTY2K15SJB3PCFN3D5";
    private const string QueueUrl = "http://localhost:4566/000000000000/waste_obligations_analytics_events_queue";
    private const string ReceiptHandle = "receipt-handle-1";

    [Fact]
    public async Task Start_WhenProcessingIsDisabled_ShouldLogAndNotReceive()
    {
        var sqsClient = Substitute.For<IAmazonSQS>();
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger, processingEnabled: false);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
        await subject.StopAsync(TestContext.Current.CancellationToken);

        logger.Messages.Should().ContainSingle("Analytics audit event consumption is off");
        await sqsClient
            .DidNotReceive()
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_WhenDeclarationAndCalculationReceived_ShouldLogAndDeleteBothMessages()
    {
        const string calculationEventId = "calculation-event-1";
        const string calculationEntityId = "oblcalc_65f1f6570bb08052a8a27c01";
        const string calculationReceipt = "calculation-receipt";
        ReceiveMessageRequest? request = null;
        var deletionCount = 0;
        var deleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Do<ReceiveMessageRequest>(x => request = x), Arg.Any<CancellationToken>())
            .Returns(
                MessageThenWait(
                    CreateMessage(Body()),
                    CreateMessage(Body(calculationEventId, calculationEntityId), receiptHandle: calculationReceipt)
                )
            );
        sqsClient
            .DeleteMessageAsync(QueueUrl, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new DeleteMessageResponse())
            .AndDoes(_ =>
            {
                if (Interlocked.Increment(ref deletionCount) == 2)
                    deleted.TrySetResult();
            });
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            await deleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        finally
        {
            await subject.StopAsync(TestContext.Current.CancellationToken);
        }

        request.Should().NotBeNull();
        request.MessageAttributeNames.Should().Equal("All");
        logger.Messages.Should().Contain(x => x.Contains(EventId) && x.Contains(EntityId));
        logger.Messages.Should().Contain(x => x.Contains(calculationEventId) && x.Contains(calculationEntityId));
        await sqsClient.Received(1).DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>());
        await sqsClient.Received(1).DeleteMessageAsync(QueueUrl, calculationReceipt, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_WhenNoMessagesReceived_ShouldNotLogErrorOrDeleteMessage()
    {
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                received.TrySetResult();

                return Task.FromResult(new ReceiveMessageResponse());
            });
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger, pollIntervalSeconds: 30);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await subject.StopAsync(TestContext.Current.CancellationToken);

        logger.Entries.Should().NotContain(x => x.Level == LogLevel.Error);
        await sqsClient
            .DidNotReceive()
            .DeleteMessageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_WhenCompressedMessageReceived_ShouldDecompressLogAndDeleteMessage()
    {
        var deleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(MessageThenWait(CreateMessage(Compress(Body()), contentEncoding: "gzip+base64")));
        sqsClient
            .DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>())
            .Returns(new DeleteMessageResponse())
            .AndDoes(_ => deleted.TrySetResult());
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await deleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await subject.StopAsync(TestContext.Current.CancellationToken);

        logger.Messages.Should().Contain(x => x.Contains(EventId) && x.Contains(EntityId));
        await sqsClient.Received(1).DeleteMessageAsync(QueueUrl, ReceiptHandle, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_WhenMessageContentEncodingIsUnsupported_ShouldLogErrorAndNotDeleteMessage()
    {
        const string contentEncoding = "br";
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(MessageThenWait(CreateMessage(Body(), contentEncoding: contentEncoding)));
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await WaitForLog(logger, "Analytics audit event consumption failed");
        await subject.StopAsync(TestContext.Current.CancellationToken);

        logger
            .Entries.Should()
            .ContainSingle(x =>
                x.Level == LogLevel.Error
                && x.Message == "Analytics audit event consumption failed"
                && x.Exception is InvalidOperationException
                && x.Exception.Message.Contains(contentEncoding)
            );
        await sqsClient
            .DidNotReceive()
            .DeleteMessageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_WhenReceiveFails_ShouldLogError()
    {
        const string failureMessage = "SQS receive failed";
        var sqsClient = Substitute.For<IAmazonSQS>();
        sqsClient
            .ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(FailureThenWait(new InvalidOperationException(failureMessage)));
        var logger = new RecordingLogger<AnalyticsAuditEventConsumer>();
        var subject = CreateSubject(sqsClient, logger);

        await subject.StartAsync(TestContext.Current.CancellationToken);
        await WaitForLog(logger, "Analytics audit event consumption failed");
        await subject.StopAsync(TestContext.Current.CancellationToken);

        logger
            .Entries.Should()
            .ContainSingle(x =>
                x.Level == LogLevel.Error
                && x.Message == "Analytics audit event consumption failed"
                && x.Exception is InvalidOperationException
                && x.Exception.Message == failureMessage
            );
    }

    private static AnalyticsAuditEventConsumer CreateSubject(
        IAmazonSQS sqsClient,
        ILogger<AnalyticsAuditEventConsumer> logger,
        bool processingEnabled = true,
        int pollIntervalSeconds = 1,
        IBackgroundObligationCalculationService? service = null,
        IObligationComparisonMetrics? metrics = null
    ) =>
        new(
            sqsClient,
            service ?? Substitute.For<IBackgroundObligationCalculationService>(),
            metrics ?? Substitute.For<IObligationComparisonMetrics>(),
            Options.Create(
                new AnalyticsAuditEventConsumerOptions
                {
                    QueueUrl = QueueUrl,
                    ProcessingEnabled = processingEnabled,
                    BatchSize = 10,
                    WaitTimeSeconds = 0,
                    PollIntervalSeconds = pollIntervalSeconds,
                }
            ),
            logger
        );

    private static async Task WaitForLog(RecordingLogger<AnalyticsAuditEventConsumer> logger, string message)
    {
        using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        while (!logger.Messages.Contains(message))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationTokenSource.Token);
        }
    }

    private static Func<CallInfo, Task<ReceiveMessageResponse>> MessageThenWait(params Message[] messages)
    {
        var receivedCount = 0;

        return call =>
        {
            if (Interlocked.Increment(ref receivedCount) == 1)
            {
                return Task.FromResult(new ReceiveMessageResponse { Messages = [.. messages] });
            }

            var cancellationToken = call.ArgAt<CancellationToken>(1);

            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken)
                .ContinueWith(_ => new ReceiveMessageResponse(), CancellationToken.None);
        };
    }

    private static Func<CallInfo, Task<ReceiveMessageResponse>> FailureThenWait(Exception exception)
    {
        var receivedCount = 0;

        return call =>
        {
            if (Interlocked.Increment(ref receivedCount) == 1)
            {
                return Task.FromException<ReceiveMessageResponse>(exception);
            }

            var cancellationToken = call.ArgAt<CancellationToken>(1);

            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken)
                .ContinueWith(_ => new ReceiveMessageResponse(), CancellationToken.None);
        };
    }

    private static Message CreateMessage(
        string body,
        string? contentEncoding = null,
        string receiptHandle = ReceiptHandle
    )
    {
        var message = new Message
        {
            Body = body,
            MessageAttributes = [],
            ReceiptHandle = receiptHandle,
        };

        if (contentEncoding is not null)
        {
            message.MessageAttributes["Content-Encoding"] = new()
            {
                DataType = "String",
                StringValue = contentEncoding,
            };
        }

        return message;
    }

    private static string CalculationBody(Guid organisationId, int year, bool hasEvents = false) =>
        System.Text.Json.JsonSerializer.Serialize(
            new
            {
                entity = "obligation_calculation",
                after = new
                {
                    id = "65f1f6570bb08052a8a27c01",
                    version = 1,
                    schemaVersion = "v1.0",
                    submitterOrganisationId = organisationId,
                    submitterType = "ComplianceScheme",
                    obligationYear = year,
                    calculatedOn = "2026-01-02T03:04:05Z",
                    producers = new[]
                    {
                        new
                        {
                            producerOrganisationId = Guid.NewGuid(),
                            daysObligated = 365,
                            events = hasEvents
                                ? new object[]
                                {
                                    new
                                    {
                                        code = 2,
                                        action = "Joined",
                                        date = "2026-01-01",
                                    },
                                }
                                : [],
                            materials = new[]
                            {
                                new
                                {
                                    materialCode = "PL",
                                    inputKilograms = 10000,
                                    inputTonnes = 10,
                                    obligationTonnes = 5,
                                },
                            },
                        },
                    },
                },
            }
        );

    private static string Body(string eventId = EventId, string entityId = EntityId) =>
        $$"""
            {
              "eventId": "{{eventId}}",
              "entityId": "{{entityId}}"
            }
            """;

    private static string Compress(string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        using var output = new MemoryStream();

        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize))
        {
            gzip.Write(bytes);
        }

        return Convert.ToBase64String(output.ToArray());
    }
}
