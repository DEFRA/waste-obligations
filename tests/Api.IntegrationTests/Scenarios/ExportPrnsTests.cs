using AwesomeAssertions;
using Defra.WasteObligations.Testing;
using Defra.WasteObligations.Testing.Authentication;
using Defra.WasteObligations.Testing.Extensions.WireMock;

namespace Defra.WasteObligations.Api.IntegrationTests.Scenarios;

public class ExportPrnsTests : IntegrationTestBase
{
    [Fact]
    public async Task ExportStreamsTheAuthenticatedProviderResponseThroughTheApi()
    {
        var org = Guid.NewGuid();
        await WireMockContext.WireMockAdminApi.StubTokenRequest(
            expiryInSeconds: 60,
            clientId: ClientIds.PrnCommonBackend
        );
        await WireMockContext.WireMockAdminApi.StubWasteOrganisationsOrganisationRequest(
            org,
            BasicAuthCredential.ForClient(ClientIds.WasteOrganisations)
        );
        await WireMockContext.WireMockAdminApi.StubPrnExport(
            org,
            OAuth2Extensions.AccessToken,
            2026,
            "issueDate[desc]",
            [
                ["organisationId", "obligationYear", "prnNumber"],
                [org, "2026", "PRN001"],
            ]
        );

        var response = await CreateClient()
            .GetAsync(
                $"/organisations/{org}/prns/export?obligationYear=2026&fields=number&sort=issuedAt[desc]",
                HttpCompletionOption.ResponseHeadersRead,
                TestContext.Current.CancellationToken
            );

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Should()
            .Equal("""["number"]""", """["PRN001"]""", """{"count":1}""");
    }
}
