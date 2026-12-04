using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AutoFixture;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Services;
using Defra.WasteObligations.Api.Services.WasteOrganisations;
using Defra.WasteObligations.AuditEvents.Entities;
using Defra.WasteObligations.Testing;
using Defra.WasteObligations.Testing.Authentication;
using Defra.WasteObligations.Testing.Extensions.WireMock;
using Defra.WasteObligations.Testing.Fixtures.Dtos;
using MongoDB.Driver;
using ComplianceDeclaration = Defra.WasteObligations.Api.Dtos.ComplianceDeclaration;
using WasteOrganisationsOrganisationFixture = Defra.WasteObligations.Testing.Fixtures.WasteOrganisations.OrganisationFixture;

namespace Defra.WasteObligations.Api.IntegrationTests.Scenarios;

public class CreateComplianceDeclarationTests : IntegrationTestBase
{
    private const string Analytics = "analytics";
    private const string RegulatorName = "Regulator";
    private const string RegulatorLeading = "The Regulator";
    private const string RegulatorInline = "the Regulator";

    [Fact]
    public async Task WhenOrganisationFound_ShouldBeCreated()
    {
        var organisationId = Guid.NewGuid();
        using var sqsClient = CreateSqsClient();
        await WireMockContext.WireMockAdminApi.StubWasteOrganisationsOrganisationRequest(
            organisationId,
            BasicAuthCredential.ForClient(ClientIds.WasteOrganisations)
        );
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TraceHeaderName, TraceId);

        var response = await client.PostAsJsonAsync(
            Testing.Endpoints.Organisations.ComplianceDeclarations.Create(organisationId),
            CreateComplianceDeclarationRequestFixture
                .DirectProducer(organisationId)
                .With(
                    x => x.ObligationYear,
                    CurrentObligationYearProvider.GetCurrentObligationYear(DateTimeOffset.UtcNow)
                )
                .Create(),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var result = await response.Content.ReadFromJsonAsync<ComplianceDeclaration>(
            cancellationToken: TestContext.Current.CancellationToken
        );

        result.Should().NotBeNull();
        result.ObligationCoveragePercentage.Should().Be(0m);

        var complianceDeclaration = await client.GetFromJsonAsync<ComplianceDeclaration>(
            Testing.Endpoints.Organisations.ComplianceDeclarations.Read(organisationId, result.Id),
            TestContext.Current.CancellationToken
        );

        result.Should().BeEquivalentTo(complianceDeclaration);

        await AsyncWaiter.WaitForAsync(async () =>
        {
            var entries = await WireMockContext.WireMockAdminApi.GetGovukNotifySendEmail();

            entries.Should().ContainSingle();

            AssertSubmittedEmailTemplate(
                entries[0].Request?.Body,
                GovukNotifyTemplateIds.ComplianceDeclarationSubmissionDirectProducerEnglish,
                RegulatorLeading,
                RegulatorInline
            );
        });

        await AsyncWaiter.WaitForAsync(
            async () =>
            {
                var auditEvent = await AuditEvents
                    .Find(x => x.EntityId == result.Id)
                    .SingleAsync(TestContext.Current.CancellationToken);

                auditEvent.TraceId.Should().Be(TraceId);
                auditEvent.Dispatches.Should().ContainKey(Analytics);
                auditEvent.Dispatches[Analytics].Status.Should().Be(AuditEventDispatchStatus.Dispatched);
                auditEvent.Dispatches[Analytics].Date.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
            },
            delay: TimeSpan.FromMilliseconds(100)
        );

        await AssertAnalyticsEventQueued(sqsClient, result.Id, "create", "submission.created");
    }

    [Fact]
    public async Task WhenComplianceScheme_ShouldSendComplianceSchemeSubmittedEmail()
    {
        var organisationId = Guid.NewGuid();
        await WireMockContext.WireMockAdminApi.StubWasteOrganisationsOrganisationRequest(
            organisationId,
            BasicAuthCredential.ForClient(ClientIds.WasteOrganisations)
        );
        var client = CreateClient();

        var response = await client.PostAsJsonAsync(
            Testing.Endpoints.Organisations.ComplianceDeclarations.Create(organisationId),
            CreateComplianceDeclarationRequestFixture
                .ComplianceScheme(organisationId)
                .With(
                    x => x.ObligationYear,
                    CurrentObligationYearProvider.GetCurrentObligationYear(DateTimeOffset.UtcNow)
                )
                .Create(),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.Created);

        await AsyncWaiter.WaitForAsync(async () =>
        {
            var entries = await WireMockContext.WireMockAdminApi.GetGovukNotifySendEmail();

            entries.Should().ContainSingle();

            AssertSubmittedEmailTemplate(
                entries[0].Request?.Body,
                GovukNotifyTemplateIds.ComplianceDeclarationSubmissionComplianceSchemeEnglish,
                RegulatorLeading,
                RegulatorInline
            );
        });
    }

    [Theory]
    [InlineData(true, GovukNotifyTemplateIds.ComplianceDeclarationSubmissionDirectProducerWelsh)]
    [InlineData(false, GovukNotifyTemplateIds.ComplianceDeclarationSubmissionComplianceSchemeWelsh)]
    public async Task WhenWelshOrganisation_ShouldSendWelshSubmittedEmail(
        bool directProducer,
        string expectedTemplateId
    )
    {
        var organisationId = Guid.NewGuid();
        await WireMockContext.WireMockAdminApi.StubWasteOrganisationsOrganisationRequest(
            organisationId,
            BasicAuthCredential.ForClient(ClientIds.WasteOrganisations),
            WasteOrganisationsOrganisationFixture
                .Default(organisationId)
                .With(x => x.BusinessCountry, BusinessCountry.Wales)
                .Create()
        );
        var client = CreateClient();
        var request = directProducer
            ? CreateComplianceDeclarationRequestFixture
                .DirectProducer(organisationId)
                .With(
                    x => x.ObligationYear,
                    CurrentObligationYearProvider.GetCurrentObligationYear(DateTimeOffset.UtcNow)
                )
                .Create()
            : CreateComplianceDeclarationRequestFixture
                .ComplianceScheme(organisationId)
                .With(
                    x => x.ObligationYear,
                    CurrentObligationYearProvider.GetCurrentObligationYear(DateTimeOffset.UtcNow)
                )
                .Create();

        var response = await client.PostAsJsonAsync(
            Testing.Endpoints.Organisations.ComplianceDeclarations.Create(organisationId),
            request,
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var result = await response.Content.ReadFromJsonAsync<ComplianceDeclaration>(
            cancellationToken: TestContext.Current.CancellationToken
        );
        result.Should().NotBeNull();
        result.Organisation.BusinessCountry.Should().Be(BusinessCountry.Wales);

        await AsyncWaiter.WaitForAsync(async () =>
        {
            var entries = await WireMockContext.WireMockAdminApi.GetGovukNotifySendEmail();

            entries.Should().ContainSingle();

            AssertSubmittedEmailTemplate(entries[0].Request?.Body, expectedTemplateId, RegulatorName, RegulatorName);
        });
    }

    private static void AssertSubmittedEmailTemplate(
        string? body,
        string expectedTemplateId,
        string expectedRegulatorLeading,
        string expectedRegulatorInline
    )
    {
        if (body is null)
            throw new InvalidOperationException("Expected GOV.UK Notify request body.");

        using var jsonDocument = JsonDocument.Parse(body);
        var personalisation = jsonDocument.RootElement.GetProperty("personalisation");

        jsonDocument.RootElement.GetProperty("template_id").GetString().Should().Be(expectedTemplateId);
        personalisation.GetProperty("regulatorLeading").GetString().Should().Be(expectedRegulatorLeading);
        personalisation.GetProperty("regulatorInline").GetString().Should().Be(expectedRegulatorInline);
    }
}
