using System.Net;
using System.Text.Json;
using AutoFixture;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Consumers;
using Defra.WasteObligations.Api.Data;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services.PrnCommonBackend;
using Defra.WasteObligations.Api.Utils.Http;
using Defra.WasteObligations.Api.Utils.Logging;
using Defra.WasteObligations.AuditEvents.Logging;
using Defra.WasteObligations.Testing;
using Defra.WasteObligations.Testing.Extensions.WireMock;
using Defra.WasteObligations.Testing.Fixtures.PrnCommonBackend;
using Microsoft.AspNetCore.HeaderPropagation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;

namespace Defra.WasteObligations.Api.Tests.Services.PrnCommonBackend;

public class PrnCommonBackendServiceTests : WireMockTestBase
{
    private const string ProviderFields =
        "organisationId,obligationYear,prnNumber,isExport,prnStatus,issuedByOrg,organisationName,accreditationNumber,issueDate,decemberWaste,materialName,processToBeUsed,tonnageValue,statusUpdatedOn,lastUpdatedDate,issuerNotes";

    private static PrnExportProjection Download =>
        PrnExportProjection.Create(
            "number,type,status,issuer.organisationName,recipient.displayName,accreditationNumber,issuedAt,decemberWaste,obligationYear,material,recyclingProcess,tonnage,audit.acceptedAt,audit.cancelledAt,additionalNotes,audit.updatedAt".Split(
                ','
            ),
            "issuedAt[desc],number[asc]"
        )!;

    [Fact]
    public void ExportResolvesOnlySelectedDependenciesAndDoesNotReturnSortKeys()
    {
        var export = PrnExportProjection.Create(
            ["audit.rejectedAt", "audit.acceptedAt", "number"],
            "issuer.organisationName[asc]"
        )!;
        export
            .ProviderFields.Should()
            .Equal("organisationId", "obligationYear", "prnNumber", "prnStatus", "statusUpdatedOn");
        export.ProviderSort.Should().Be("issuedByOrg[asc]");
        var org = Guid.NewGuid();
        var date = DateTimeOffset.UnixEpoch;
        var values = JsonSerializer.SerializeToElement(new object[] { org, "2026", "A", "REJECTED", date });
        export.Read(values.EnumerateArray().ToArray(), org, 2026).Should().Equal(date, null, "A");
    }

    [Fact]
    public void ExportMapsAdditionalPublicFieldsIncludingUnavailableRecipientDetails()
    {
        var export = PrnExportProjection.Create(
            [
                "recipient.organisationId",
                "id",
                "accreditationYear",
                "reprocessingSite",
                "reprocessorExporterAgency",
                "authorisedBy.name",
                "authorisedBy.position",
                "audit.createdAt",
                "recipient.name",
                "recipient.tradingName",
                "recipient.registrationType",
            ],
            null
        )!;
        export.ProviderSort.Should().BeNull();
        var org = Guid.NewGuid();
        var id = Guid.NewGuid();
        var date = DateTimeOffset.UnixEpoch;
        var values = JsonSerializer.SerializeToElement(
            new object[] { org, "2026", id, "2025", "Site", "Agency", "Name", "Role", date }
        );
        export
            .Read(values.EnumerateArray().ToArray(), org, 2026)
            .Should()
            .Equal(org, id, 2025, "Site", "Agency", "Name", "Role", date, null, null, null);
    }

    [Fact]
    public void ExportRejectsMissingRequiredText()
    {
        var org = Guid.NewGuid();
        var values = JsonSerializer.SerializeToElement(new object[] { org, "2026", "" });
        var export = PrnExportProjection.Create(["number"], null)!;
        Assert.Throws<InvalidDataException>(() => export.Read(values.EnumerateArray().ToArray(), org, 2026));
    }

    [Theory]
    [InlineData("organisation")]
    [InlineData("year")]
    [InlineData("width")]
    public async Task ExportRejectsRowsOutsideTheRequest(string mismatch)
    {
        var org = Guid.NewGuid();
        var values = new object?[ProviderFields.Split(',').Length];
        values[0] = mismatch == "organisation" ? Guid.NewGuid() : org;
        values[1] = mismatch == "year" ? "2027" : "2026";
        object?[][] body = [ProviderFields.Split(','), mismatch == "width" ? [] : values];
        WireMock
            .Given(Request.Create().UsingGet().WithPath("/api/v1/prn/export"))
            .RespondWith(Response.Create().WithBodyAsJson(body));
        var rows = CreateSubject(Context.HttpClient)
            .ExportPrns(org, 2026, Download, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await rows.ToListAsync(TestContext.Current.CancellationToken)
        );
    }

    [Theory]
    [InlineData("ACCEPTED", "Accepted")]
    [InlineData("CANCELLED", "Cancelled")]
    [InlineData("AWAITINGACCEPTANCE", "AwaitingAcceptance")]
    public async Task ExportValidatesAndMapsCompactRows(string providerStatus, string status)
    {
        var org = Guid.NewGuid();
        var date = DateTime.UnixEpoch;
        object[][] data =
        [
            ProviderFields.Split(','),
            [
                org,
                "2026",
                "A",
                true,
                providerStatus,
                "Issuer",
                "Recipient",
                "ACC",
                date,
                false,
                "Paper/board",
                "R4",
                5,
                date,
                date,
                "note",
            ],
        ];
        WireMock
            .Given(
                Request
                    .Create()
                    .UsingGet()
                    .WithPath("/api/v1/prn/export")
                    .WithHeader("X-EPR-ORGANISATION", org.ToString())
                    .WithParam("obligationYear", "2026")
            )
            .RespondWith(Response.Create().WithBodyAsJson(data));

        var result = await CreateSubject(Context.HttpClient)
            .ExportPrns(org, 2026, Download, TestContext.Current.CancellationToken)
            .SingleAsync(TestContext.Current.CancellationToken);
        var query = WireMock.LogEntries.Single().RequestMessage!.RawQuery;
        Uri.UnescapeDataString(query).Should().Contain($"fields={ProviderFields}");
        Uri.UnescapeDataString(query).Should().Contain("sort=issueDate[desc],prnNumber[asc]");
        result
            .Should()
            .Equal(
                "A",
                "PERN",
                status,
                "Issuer",
                "Recipient",
                "ACC",
                DateTimeOffset.UnixEpoch,
                false,
                2026,
                "Paper",
                "R4",
                5,
                status == "Accepted" ? DateTimeOffset.UnixEpoch : null,
                status == "Cancelled" ? DateTimeOffset.UnixEpoch : null,
                "note",
                DateTimeOffset.UnixEpoch
            );
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[[\"wrong\"]]")]
    public async Task ExportRejectsMissingOrUnexpectedHeader(string body)
    {
        WireMock
            .Given(Request.Create().UsingGet().WithPath("/api/v1/prn/export"))
            .RespondWith(Response.Create().WithBody(body));
        var rows = CreateSubject(Context.HttpClient)
            .ExportPrns(Guid.NewGuid(), 2026, Download, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await rows.ToListAsync(TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task SearchPrns_WhenExactObligationYearSpecified_ShouldSendItIndependently()
    {
        var subject = CreateSubject(Context.HttpClient);
        var search = new PrnSearchRequest
        {
            Page = 2,
            PageSize = 100,
            ObligationYear = 2025,
        };
        WireMock.StubPrnCommonBackendPrnSearchRequest(search);

        await subject.SearchPrns(Guid.NewGuid(), search, TestContext.Current.CancellationToken);

        var request = WireMock.LogEntries.Single(x => x.RequestMessage?.Path == "/api/v1/prn/search").RequestMessage;
        request.Should().NotBeNull();
        request.RawQuery.Should().Contain("obligationYear=2025");
        request.RawQuery.Should().NotContain("acceptableIntoYear");
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task SendObligationCalculation_PostsOnlyPrnFieldsAndRequiresSuccess(HttpStatusCode status)
    {
        const string path = "/api/v1/prn/obligationcalculations/cdp";
        var submitter = Guid.NewGuid();
        var producer = Guid.NewGuid();
        var calculation = new ObligationCalculationPayload
        {
            Id = "calculation",
            Version = 2,
            SchemaVersion = "v1.0",
            SubmitterOrganisationId = submitter,
            SubmitterType = ObligationSubmitterType.ComplianceScheme,
            ObligationYear = 2026,
            CalculatedOn = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            Producers =
            [
                new()
                {
                    ProducerOrganisationId = producer,
                    DaysObligated = 100,
                    Materials =
                    [
                        new()
                        {
                            MaterialCode = "PL",
                            InputKilograms = 10340,
                            InputTonnes = 10,
                            ObligationTonnes = 5,
                        },
                        new()
                        {
                            MaterialCode = "AL",
                            InputKilograms = 2000,
                            InputTonnes = 2,
                            ObligationTonnes = 1,
                        },
                    ],
                },
            ],
        };
        Services.Replace(
            ServiceDescriptor.Singleton<IOptions<TraceHeader>>(
                Options.Create(new TraceHeader { Name = TraceHeaderName })
            )
        );
        await using var sp = Services.BuildServiceProvider();
        var service = sp.GetRequiredService<IBackgroundObligationCalculationService>();
        WireMock.StubTokenRequest();
        WireMock
            .Given(
                Request
                    .Create()
                    .UsingPost()
                    .WithPath(path)
                    .WithHeader("X-EPR-ORGANISATION", submitter.ToString("D"))
                    .WithHeader(TraceHeaderName, TraceId)
            )
            .RespondWith(Response.Create().WithStatusCode(status));

        using var correlation = CorrelationContext.Begin(NullLogger.Instance, TraceId);
        var send = () => service.SendObligationCalculation(calculation, TestContext.Current.CancellationToken);
        if (status == HttpStatusCode.NoContent)
            await send();
        else
            (await send.Should().ThrowAsync<HttpRequestException>()).Which.StatusCode.Should().Be(status);

        var requests = WireMock.LogEntries.Where(x => x.RequestMessage?.Path == path).ToList();
        var expected = $$"""
            {
              "submitterId": "{{submitter}}", "submitterType": "ComplianceScheme",
              "obligationYear": 2026, "calculatedOn": "2026-01-02T03:04:05+00:00",
              "producers": [{ "organisationId": "{{producer}}", "materials": [
                { "materialCode": "PL", "tonnage": 10, "materialObligationValue": 5 },
                { "materialCode": "AL", "tonnage": 2, "materialObligationValue": 1 }
              ] }]
            }
            """;
        requests.Should().NotBeEmpty();
        foreach (var entry in requests)
        {
            JsonElement
                .DeepEquals(JsonElement.Parse(entry.RequestMessage!.Body!), JsonElement.Parse(expected))
                .Should()
                .BeTrue();
        }
    }

    [Fact]
    public async Task BackgroundObligationCalculations_PropagatesCorrelationContext()
    {
        Services.Replace(
            ServiceDescriptor.Singleton<IOptions<TraceHeader>>(
                Options.Create(new TraceHeader { Name = TraceHeaderName })
            )
        );
        await using var sp = Services.BuildServiceProvider();
        var service = sp.GetRequiredService<IBackgroundObligationCalculationService>();
        var organisationId = Guid.NewGuid();
        var path = $"/api/v1/prn/organisation/{organisationId:D}/obligation-calculations/2026";
        WireMock.StubTokenRequest();
        WireMock
            .Given(Request.Create().UsingGet().WithPath(path))
            .RespondWith(Response.Create().WithHeader("Content-Type", "application/json").WithBody("[]"));

        using var correlation = CorrelationContext.Begin(NullLogger.Instance, TraceId);
        var result = await service.ReadObligationCalculations(
            organisationId,
            2026,
            TestContext.Current.CancellationToken
        );

        result.Should().BeEmpty();
        WireMock
            .LogEntries.Single(x => x.RequestMessage?.Path == path)
            .RequestMessage!.Headers.Should()
            .ContainKey(TraceHeaderName)
            .WhoseValue.Should()
            .Contain(TraceId);
    }

    [Fact]
    public async Task ReadObligationCalculations_ReturnsStoredRecords()
    {
        var submitterId = Guid.NewGuid();
        var organisationId = Guid.NewGuid();
        const int year = 2026;
        WireMock
            .Given(
                Request
                    .Create()
                    .UsingGet()
                    .WithPath($"/api/v1/prn/organisation/{submitterId:D}/obligation-calculations/{year}")
            )
            .RespondWith(
                Response
                    .Create()
                    .WithHeader("Content-Type", "application/json")
                    .WithBody(
                        $$"""
                        [{"submitterId":"{{submitterId}}","submitterType":"ComplianceScheme","organisationId":"{{organisationId}}","year":2026,"materialCode":"PL","tonnage":100,"materialObligationValue":42,"calculatedOn":"2026-01-02T03:04:05Z"}]
                        """
                    )
            );

        var result = await CreateSubject(Context.HttpClient)
            .ReadObligationCalculations(submitterId, year, TestContext.Current.CancellationToken);

        result
            .Should()
            .ContainSingle()
            .Which.Should()
            .BeEquivalentTo(
                new ObligationCalculationResponse
                {
                    SubmitterId = submitterId,
                    SubmitterType = "ComplianceScheme",
                    OrganisationId = organisationId,
                    Year = year,
                    MaterialCode = "PL",
                    Tonnage = 100,
                    MaterialObligationValue = 42,
                    CalculatedOn = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
                }
            );
    }

    [Fact]
    public async Task ReadObligationCalculations_WhenRequestFails_Throws()
    {
        var submitterId = Guid.NewGuid();
        WireMock
            .Given(
                Request
                    .Create()
                    .UsingGet()
                    .WithPath($"/api/v1/prn/organisation/{submitterId:D}/obligation-calculations/2026")
            )
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.BadRequest));

        var act = () =>
            CreateSubject(Context.HttpClient)
                .ReadObligationCalculations(submitterId, 2026, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    private const string PRN_STATUS_ACCEPTED = "ACCEPTED";
    private const string PRN_STATUS_REJECTED = "REJECTED";

    private const string TraceHeaderName = "x-cdp-request-id";
    private const string TraceId = "trace-id";

    private ServiceCollection Services { get; }

    public PrnCommonBackendServiceTests(WireMockContext context)
        : base(context)
    {
        var config = new Dictionary<string, string?>
        {
            { $"{PrnCommonBackendOptions.SectionName}:BaseAddress", context.BaseAddress },
            { $"{PrnCommonBackendOptions.SectionName}:TokenEndpoint", $"{context.BaseAddress}/token" },
            { $"{PrnCommonBackendOptions.SectionName}:ClientId", "client_id" },
            { $"{PrnCommonBackendOptions.SectionName}:ClientSecret", "client_secret" },
            { $"{PrnCommonBackendOptions.SectionName}:Scope", "scope" },
            { $"{PrnCommonBackendOptions.SectionName}:TotalRequestTimeout:Timeout", "00:00:40" },
            { $"{PrnCommonBackendOptions.SectionName}:AttemptTimeout:Timeout", "00:00:05" },
        };

        Services = [];
        Services.AddHttpContextAccessor();
        Services.AddHeaderPropagation(options => options.Headers.Add(TraceHeaderName));
        Services.AddPrnCommonBackendService();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(config).Build());
        Services.TryAddSingleton<HeaderPropagationValues>();
        Services.AddTransient<ProxyHttpMessageHandler>();
    }

    [Fact]
    public async Task RequiredService_ShouldNotBeNull()
    {
        await using var sp = Services.BuildServiceProvider();

        var service = sp.GetService<IPrnCommonBackendService>();

        service.Should().NotBeNull();
    }

    [Fact]
    public async Task OrganisationObligationSource_ShouldNotBeNull()
    {
        await using var sp = Services.BuildServiceProvider();

        var service = sp.GetService<IOrganisationObligationSource>();

        service.Should().NotBeNull();
    }

    [Fact]
    public async Task ReadObligations_ShouldReturnData()
    {
        await using var sp = Services.BuildServiceProvider();

        var service = sp.GetRequiredService<IPrnCommonBackendService>();
        sp.GetRequiredService<HeaderPropagationValues>().Headers = new Dictionary<string, StringValues>();
        const int year = 2026;
        const string accessToken = "access_token";

        WireMock.StubTokenRequest();
        WireMock.StubPrnCommonBackendObligationsRequest(
            year,
            ObligationFixture.OrganisationId.ToString("D"),
            accessToken
        );

        var obligations = (
            await service.ReadObligations(ObligationFixture.OrganisationId, year, TestContext.Current.CancellationToken)
        ).ToList();

        obligations.Should().ContainSingle();
    }

    [Fact]
    public async Task ReadObligations_ShouldPropagateTraceHeader()
    {
        await using var sp = Services.BuildServiceProvider();

        var service = sp.GetRequiredService<IPrnCommonBackendService>();
        sp.GetRequiredService<HeaderPropagationValues>().Headers = new Dictionary<string, StringValues>
        {
            [TraceHeaderName] = TraceId,
        };
        const int year = 2026;

        WireMock.StubTokenRequest();
        WireMock.StubPrnCommonBackendObligationsRequest(year, ObligationFixture.OrganisationId.ToString("D"));

        await service.ReadObligations(ObligationFixture.OrganisationId, year, TestContext.Current.CancellationToken);

        var request = WireMock
            .LogEntries.Single(x => x.RequestMessage?.Path == $"/api/v1/prn/obligationcalculation/{year}")
            .RequestMessage;
        request.Should().NotBeNull();
        request.Headers.Should().ContainKey(TraceHeaderName).WhoseValue.Should().Contain(TraceId);
    }

    [Fact]
    public async Task OrganisationObligationSource_ShouldNotPropagateTraceHeader()
    {
        await using var sp = Services.BuildServiceProvider();

        var service = sp.GetRequiredService<IOrganisationObligationSource>();
        sp.GetRequiredService<HeaderPropagationValues>().Headers = new Dictionary<string, StringValues>
        {
            [TraceHeaderName] = TraceId,
        };
        const int year = 2026;

        WireMock.StubTokenRequest();
        WireMock.StubPrnCommonBackendObligationsRequest(year, ObligationFixture.OrganisationId.ToString("D"));

        await service.ReadObligations(ObligationFixture.OrganisationId, year, TestContext.Current.CancellationToken);

        var request = WireMock
            .LogEntries.Single(x => x.RequestMessage?.Path == $"/api/v1/prn/obligationcalculation/{year}")
            .RequestMessage;
        request.Should().NotBeNull();
        request.Headers.Should().NotContainKey(TraceHeaderName);
    }

    [Fact]
    public async Task WhenNotFound_ShouldBeEmpty()
    {
        var subject = CreateSubject(Context.HttpClient);

        var result = await subject.ReadObligations(Guid.NewGuid(), 2026, TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task ReadObligations_WhenBadRequestIdentifiesUnsupportedYear_ShouldReturnEmptyAndLogInformation()
    {
        const int year = 2023;
        var organisationId = Guid.NewGuid();
        var logger = new RecordingLogger<PrnCommonBackendService>();
        var subject = CreateSubject(Context.HttpClient, logger);
        WireMock
            .Given(Request.Create().UsingGet().WithPath($"/api/v1/prn/obligationcalculation/{year}"))
            .RespondWith(
                Response.Create().WithStatusCode(HttpStatusCode.BadRequest).WithBody($"Invalid year provided: {year}.")
            );

        var result = await subject.ReadObligations(organisationId, year, TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
        logger.Entries.Should().HaveCount(2);
        logger
            .Entries[0]
            .Message.Should()
            .Be($"Sending PRN common backend request with X-EPR-ORGANISATION header value {organisationId:D}");
        logger.Entries[0].Level.Should().Be(LogLevel.Information);
        logger.Entries[1].Level.Should().Be(LogLevel.Information);
        logger
            .Entries[1]
            .Message.Should()
            .Be(
                $"PRN common backend has no obligation data for organisation {organisationId} and unsupported obligation year {year}"
            );
    }

    [Fact]
    public async Task ReadObligations_WhenBadRequestDoesNotIdentifyUnsupportedYear_ShouldThrow()
    {
        const int year = 2023;
        var subject = CreateSubject(Context.HttpClient);
        WireMock
            .Given(Request.Create().UsingGet().WithPath($"/api/v1/prn/obligationcalculation/{year}"))
            .RespondWith(
                Response.Create().WithStatusCode(HttpStatusCode.BadRequest).WithBody("Unexpected request failure")
            );

        var act = () => subject.ReadObligations(Guid.NewGuid(), year, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task ReadPrn_ShouldReturnPrnData()
    {
        await using var sp = Services.BuildServiceProvider();

        var service = sp.GetRequiredService<IPrnCommonBackendService>();
        sp.GetRequiredService<HeaderPropagationValues>().Headers = new Dictionary<string, StringValues>();
        const string accessToken = "access_token";
        var prn = PrnDataFixture.Default().Create();

        WireMock.StubTokenRequest();
        WireMock.StubPrnCommonBackendPrnRequest(prn.ExternalId, prn, prn.OrganisationId.ToString("D"), accessToken);

        var result = await service.ReadPrn(
            prn.OrganisationId,
            prn.ExternalId.ToString("D"),
            TestContext.Current.CancellationToken
        );

        result.Should().NotBeNull();
        result.Should().BeEquivalentTo(prn);
    }

    [Fact]
    public async Task ReadPrn_WhenNotFound_ShouldReturnNull()
    {
        var subject = CreateSubject(Context.HttpClient);

        var result = await subject.ReadPrn(
            Guid.NewGuid(),
            Guid.NewGuid().ToString("D"),
            TestContext.Current.CancellationToken
        );

        result.Should().BeNull();
    }

    [Fact]
    public async Task ReadPrn_WhenPrnIdNotGuid_ShouldReturnNull()
    {
        var subject = CreateSubject(Context.HttpClient);

        var result = await subject.ReadPrn(Guid.NewGuid(), "not-a-guid", TestContext.Current.CancellationToken);

        result.Should().BeNull();
    }

    [Fact]
    public async Task UpdatePrnStatus_ShouldSendStatusUpdate()
    {
        await using var sp = Services.BuildServiceProvider();

        var service = sp.GetRequiredService<IPrnCommonBackendService>();
        sp.GetRequiredService<HeaderPropagationValues>().Headers = new Dictionary<string, StringValues>();
        const string accessToken = "access_token";
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdate = new PrnStatusUpdate { PrnId = Guid.NewGuid(), Status = PRN_STATUS_ACCEPTED };

        WireMock.StubTokenRequest();
        WireMock.StubPrnCommonBackendPrnStatusUpdateRequest(
            statusUpdate,
            organisationId,
            userId,
            accessToken: accessToken
        );

        var result = await service.UpdatePrnStatus(
            organisationId,
            userId,
            statusUpdate.PrnId.ToString("D"),
            statusUpdate.Status,
            null,
            TestContext.Current.CancellationToken
        );

        result.Should().Be(PrnStatusUpdateResult.Updated);
    }

    [Fact]
    public async Task UpdatePrnStatus_ShouldLogOrganisationAndUserHeaderValues()
    {
        var logger = new RecordingLogger<PrnCommonBackendService>();
        var subject = CreateSubject(Context.HttpClient, logger);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdate = new PrnStatusUpdate { PrnId = Guid.NewGuid(), Status = PRN_STATUS_ACCEPTED };
        WireMock.StubPrnCommonBackendPrnStatusUpdateRequest(statusUpdate, organisationId, userId);

        await subject.UpdatePrnStatus(
            organisationId,
            userId,
            statusUpdate.PrnId.ToString("D"),
            statusUpdate.Status,
            null,
            TestContext.Current.CancellationToken
        );

        logger.Entries.Should().ContainSingle();
        logger.Entries[0].Level.Should().Be(LogLevel.Information);
        logger
            .Entries[0]
            .Message.Should()
            .Be(
                $"Sending PRN common backend request with X-EPR-ORGANISATION header value {organisationId:D} and X-EPR-USER header value {userId:D}"
            );
    }

    [Fact]
    public async Task UpdatePrnStatus_WhenPrnCommonBackendReturnsNotFound_ShouldReturnNotFound()
    {
        var subject = CreateSubject(Context.HttpClient);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdate = new PrnStatusUpdate { PrnId = Guid.NewGuid(), Status = PRN_STATUS_REJECTED };

        WireMock.StubPrnCommonBackendPrnStatusUpdateRequest(
            statusUpdate,
            organisationId,
            userId,
            HttpStatusCode.NotFound
        );

        var result = await subject.UpdatePrnStatus(
            organisationId,
            userId,
            statusUpdate.PrnId.ToString("D"),
            statusUpdate.Status,
            null,
            TestContext.Current.CancellationToken
        );

        result.Should().Be(PrnStatusUpdateResult.NotFound);
    }

    [Fact]
    public async Task UpdatePrnStatus_WhenPrnCommonBackendReturnsConflict_ShouldThrowConcurrencyException()
    {
        var subject = CreateSubject(Context.HttpClient);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdate = new PrnStatusUpdate { PrnId = Guid.NewGuid(), Status = PRN_STATUS_REJECTED };

        WireMock.StubPrnCommonBackendPrnStatusUpdateRequest(
            statusUpdate,
            organisationId,
            userId,
            HttpStatusCode.Conflict
        );

        var act = () =>
            subject.UpdatePrnStatus(
                organisationId,
                userId,
                statusUpdate.PrnId.ToString("D"),
                statusUpdate.Status,
                null,
                TestContext.Current.CancellationToken
            );

        await act.Should().ThrowAsync<ConcurrencyException>().WithMessage("The PRN status has already been updated.");
    }

    [Fact]
    public async Task UpdatePrnStatus_WhenPrnCommonBackendReturnsUnexpectedError_ShouldThrow()
    {
        var subject = CreateSubject(Context.HttpClient);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdate = new PrnStatusUpdate { PrnId = Guid.NewGuid(), Status = PRN_STATUS_REJECTED };

        WireMock.StubPrnCommonBackendPrnStatusUpdateRequest(
            statusUpdate,
            organisationId,
            userId,
            HttpStatusCode.InternalServerError
        );

        var act = () =>
            subject.UpdatePrnStatus(
                organisationId,
                userId,
                statusUpdate.PrnId.ToString("D"),
                statusUpdate.Status,
                null,
                TestContext.Current.CancellationToken
            );

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task UpdatePrnStatus_WhenPrnCommonBackendReturnsOtherSuccessfulResponse_ShouldReturnUpdated()
    {
        var subject = CreateSubject(Context.HttpClient);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdate = new PrnStatusUpdate { PrnId = Guid.NewGuid(), Status = PRN_STATUS_REJECTED };

        WireMock.StubPrnCommonBackendPrnStatusUpdateRequest(
            statusUpdate,
            organisationId,
            userId,
            HttpStatusCode.NoContent
        );

        var result = await subject.UpdatePrnStatus(
            organisationId,
            userId,
            statusUpdate.PrnId.ToString("D"),
            statusUpdate.Status,
            null,
            TestContext.Current.CancellationToken
        );

        result.Should().Be(PrnStatusUpdateResult.Updated);
    }

    [Fact]
    public async Task UpdatePrnStatus_WhenPrnIdIsNotGuid_ShouldReturnNotFound()
    {
        var subject = CreateSubject(Context.HttpClient);

        var result = await subject.UpdatePrnStatus(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "not-a-guid",
            PRN_STATUS_ACCEPTED,
            null,
            TestContext.Current.CancellationToken
        );

        result.Should().Be(PrnStatusUpdateResult.NotFound);
    }

    [Fact]
    public async Task SearchPrns_ShouldReturnSearchResponse()
    {
        await using var sp = Services.BuildServiceProvider();

        var service = sp.GetRequiredService<IPrnCommonBackendService>();
        sp.GetRequiredService<HeaderPropagationValues>().Headers = new Dictionary<string, StringValues>();
        const string accessToken = "access_token";
        var search = new PrnSearchRequest
        {
            Page = 2,
            PageSize = 50,
            Search = "PRN123",
            FilterBy = "accepted-all",
            SortBy = "tonnage-desc",
        };
        var response = new PrnSearchResponse { Items = [PrnDataFixture.Default().Create()], TotalItems = 51 };

        WireMock.StubTokenRequest();
        WireMock.StubPrnCommonBackendPrnSearchRequest(
            search,
            response,
            PrnDataFixture.OrganisationId.ToString("D"),
            accessToken
        );

        var result = await service.SearchPrns(
            PrnDataFixture.OrganisationId,
            search,
            TestContext.Current.CancellationToken
        );

        result.Should().BeEquivalentTo(response);
    }

    [Fact]
    public async Task SearchPrns_WhenSortIsNotSpecified_ShouldNotSendSortBy()
    {
        var subject = CreateSubject(Context.HttpClient);
        var search = new PrnSearchRequest { Page = 1, PageSize = 20 };

        WireMock.StubPrnCommonBackendPrnSearchRequest(search);

        await subject.SearchPrns(Guid.NewGuid(), search, TestContext.Current.CancellationToken);

        var request = WireMock.LogEntries.Single(x => x.RequestMessage?.Path == "/api/v1/prn/search").RequestMessage;
        request.Should().NotBeNull();
        request.RawQuery.Should().NotContain("sortBy");
    }

    [Fact]
    public async Task SearchPrns_ShouldOptOutOfUnusedSuggestions()
    {
        var subject = CreateSubject(Context.HttpClient);
        var search = new PrnSearchRequest { Page = 2, PageSize = 20 };
        WireMock.StubPrnCommonBackendPrnSearchRequest(search);

        await subject.SearchPrns(Guid.NewGuid(), search, TestContext.Current.CancellationToken);

        var request = WireMock.LogEntries.Single(x => x.RequestMessage?.Path == "/api/v1/prn/search").RequestMessage;
        request.Should().NotBeNull();
        request.RawQuery.Should().Contain("includeTypeAhead=false");
    }

    [Fact]
    public async Task SearchPrns_WhenAcceptableIntoYearIsSpecified_ShouldSendIt()
    {
        var subject = CreateSubject(Context.HttpClient);
        var search = new PrnSearchRequest
        {
            Page = 1,
            PageSize = 20,
            FilterBy = "awaiting-all",
            AcceptableIntoYear = 2027,
        };

        WireMock.StubPrnCommonBackendPrnSearchRequest(search, new PrnSearchResponse());

        await subject.SearchPrns(Guid.NewGuid(), search, TestContext.Current.CancellationToken);

        var request = WireMock.LogEntries.Single(x => x.RequestMessage?.Path == "/api/v1/prn/search").RequestMessage;
        request.Should().NotBeNull();
        request.RawQuery.Should().Contain("acceptableIntoYear=2027");
    }

    [Fact]
    public async Task SearchPrns_WhenAcceptableIntoYearIsNotSpecified_ShouldNotSendIt()
    {
        var subject = CreateSubject(Context.HttpClient);
        var search = new PrnSearchRequest { Page = 1, PageSize = 20 };

        WireMock.StubPrnCommonBackendPrnSearchRequest(search);

        await subject.SearchPrns(Guid.NewGuid(), search, TestContext.Current.CancellationToken);

        var request = WireMock.LogEntries.Single(x => x.RequestMessage?.Path == "/api/v1/prn/search").RequestMessage;
        request.Should().NotBeNull();
        request.RawQuery.Should().NotContain("acceptableIntoYear");
        request.RawQuery.Should().NotContain("obligationYear");
    }

    [Fact]
    public async Task SearchPrns_WhenPrnCommonBackendReturnsNull_ShouldThrow()
    {
        var subject = CreateSubject(Context.HttpClient);
        var search = new PrnSearchRequest
        {
            Page = 1,
            PageSize = 20,
            SortBy = "date-issued-desc",
        };

        WireMock
            .Given(Request.Create().UsingGet().WithPath("/api/v1/prn/search"))
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.OK).WithBody("null"));

        var act = () => subject.SearchPrns(Guid.NewGuid(), search, TestContext.Current.CancellationToken);

        await act.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("PRN common backend returned an empty search response");
    }

    private static PrnCommonBackendService CreateSubject(
        HttpClient httpClient,
        ILogger<PrnCommonBackendService>? logger = null
    ) => new(httpClient, logger ?? NullLogger<PrnCommonBackendService>.Instance);

    private static PrnStatusUpdate[] NewStatusUpdates(int count, string? obligationYear = null) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(_ => new PrnStatusUpdate
                {
                    PrnId = Guid.NewGuid(),
                    Status = PRN_STATUS_ACCEPTED,
                    ObligationYear = obligationYear,
                }),
        ];

    private static Task<PrnStatusUpdateResult> UpdatePrnStatusesAsync(
        PrnCommonBackendService subject,
        Guid organisationId,
        Guid userId,
        IReadOnlyCollection<PrnStatusUpdate> statusUpdates,
        int? obligationYear = null
    ) =>
        subject.UpdatePrnStatuses(
            organisationId,
            userId,
            [.. statusUpdates.Select(x => x.PrnId)],
            PRN_STATUS_ACCEPTED,
            obligationYear,
            options: new PrnStatusUpdateOptions(null, PrnStatusConflict.Message),
            TestContext.Current.CancellationToken
        );

    [Fact]
    public async Task UpdatePrnStatuses_ShouldSendEveryStatusUpdateInOneRequest()
    {
        var subject = CreateSubject(Context.HttpClient);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdates = NewStatusUpdates(count: 2);

        WireMock.StubPrnCommonBackendPrnStatusUpdatesRequest(statusUpdates, organisationId, userId);

        var result = await UpdatePrnStatusesAsync(subject, organisationId, userId, statusUpdates);

        result.Should().Be(PrnStatusUpdateResult.Updated);
        WireMock.LogEntries.Count(x => x.RequestMessage?.Path == "/api/v1/prn/status").Should().Be(1);
    }

    [Fact]
    public async Task UpdatePrnStatuses_WhenPrnCommonBackendReturnsNotFound_ShouldReturnNotFound()
    {
        var subject = CreateSubject(Context.HttpClient);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdates = NewStatusUpdates(count: 2);

        WireMock.StubPrnCommonBackendPrnStatusUpdatesRequest(
            statusUpdates,
            organisationId,
            userId,
            HttpStatusCode.NotFound
        );

        var result = await UpdatePrnStatusesAsync(subject, organisationId, userId, statusUpdates);

        result.Should().Be(PrnStatusUpdateResult.NotFound);
    }

    [Fact]
    public async Task UpdatePrnStatuses_WhenPrnCommonBackendReturnsConflict_ShouldThrowConcurrencyException()
    {
        var subject = CreateSubject(Context.HttpClient);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdates = NewStatusUpdates(count: 2);

        WireMock.StubPrnCommonBackendPrnStatusUpdatesRequest(
            statusUpdates,
            organisationId,
            userId,
            HttpStatusCode.Conflict
        );

        var act = () => UpdatePrnStatusesAsync(subject, organisationId, userId, statusUpdates);

        await act.Should()
            .ThrowAsync<ConcurrencyException>()
            .WithMessage("One or more PRNs are not in the status this update requires. No PRNs were updated.");
    }

    [Fact]
    public async Task UpdatePrnStatuses_WhenObligationYearGiven_ShouldSendItForEveryPrn()
    {
        var subject = CreateSubject(Context.HttpClient);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdates = NewStatusUpdates(count: 2, obligationYear: "2026");

        WireMock.StubPrnCommonBackendPrnStatusUpdatesRequest(statusUpdates, organisationId, userId);

        var result = await UpdatePrnStatusesAsync(subject, organisationId, userId, statusUpdates, obligationYear: 2026);

        result.Should().Be(PrnStatusUpdateResult.Updated);
    }

    [Fact]
    public async Task UpdatePrnStatuses_WhenPrnCommonBackendReturnsNotFound_ShouldLogItsDetail()
    {
        var logger = new RecordingLogger<PrnCommonBackendService>();
        var subject = CreateSubject(Context.HttpClient, logger);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var statusUpdate = new PrnStatusUpdate { PrnId = Guid.NewGuid(), Status = PRN_STATUS_ACCEPTED };
        var detail = $"{statusUpdate.PrnId:D} Prns doesn't exists in system";

        WireMock.StubPrnCommonBackendPrnStatusUpdatesRequest(
            [statusUpdate],
            organisationId,
            userId,
            HttpStatusCode.NotFound,
            problemDetail: detail
        );

        await subject.UpdatePrnStatuses(
            organisationId,
            userId,
            [statusUpdate.PrnId],
            PRN_STATUS_ACCEPTED,
            obligationYear: null,
            options: new PrnStatusUpdateOptions(null, PrnStatusConflict.Message),
            TestContext.Current.CancellationToken
        );

        logger
            .Entries.Should()
            .Contain(x =>
                x.Level == LogLevel.Warning
                && x.Message
                    == $"PRN common backend found no matching PRN for organisation {organisationId:D} in a status update of 1 PRNs: {detail}"
            );
    }

    [Fact]
    public async Task UpdatePrnStatuses_WhenNotFoundBodyIsNotJson_ShouldLogWithoutDetail()
    {
        var logger = new RecordingLogger<PrnCommonBackendService>();
        var subject = CreateSubject(Context.HttpClient, logger);
        var organisationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        WireMock
            .Given(Request.Create().UsingPost().WithPath("/api/v1/prn/status"))
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.NotFound).WithBody("not json"));

        var result = await subject.UpdatePrnStatuses(
            organisationId,
            userId,
            [Guid.NewGuid()],
            PRN_STATUS_ACCEPTED,
            obligationYear: null,
            options: new PrnStatusUpdateOptions(null, PrnStatusConflict.Message),
            TestContext.Current.CancellationToken
        );

        result.Should().Be(PrnStatusUpdateResult.NotFound);
        logger
            .Entries.Should()
            .Contain(x =>
                x.Level == LogLevel.Warning
                && x.Message.StartsWith(
                    $"PRN common backend found no matching PRN for organisation {organisationId:D}",
                    StringComparison.Ordinal
                )
            );
    }

    [Fact]
    public async Task UpdatePrnStatuses_WhenNotFoundBodyCannotBeRead_ShouldStillReturnNotFound()
    {
        var subject = CreateSubject(Context.HttpClient);
        WireMock
            .Given(Request.Create().UsingPost().WithPath("/api/v1/prn/status"))
            .RespondWith(
                Response
                    .Create()
                    .WithStatusCode(HttpStatusCode.NotFound)
                    .WithHeader("Content-Type", "application/json; charset=not-a-charset")
                    .WithBody("{}")
            );

        var result = await subject.UpdatePrnStatuses(
            Guid.NewGuid(),
            Guid.NewGuid(),
            [Guid.NewGuid()],
            PrnCommonBackendStatus.Accepted,
            obligationYear: null,
            options: new PrnStatusUpdateOptions(null, PrnStatusConflict.Message),
            TestContext.Current.CancellationToken
        );

        result.Should().Be(PrnStatusUpdateResult.NotFound);
    }
}
