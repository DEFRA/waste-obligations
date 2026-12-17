using System.Net;
using System.Net.Http.Json;
using AutoFixture;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Dtos;
using Defra.WasteObligations.Api.Services.PrnCommonBackend;
using Defra.WasteObligations.Api.Services.WasteOrganisations;
using Defra.WasteObligations.Testing;
using Defra.WasteObligations.Testing.Fakes;
using Defra.WasteObligations.Testing.Fixtures.Dtos;
using Defra.WasteObligations.Testing.Fixtures.PrnCommonBackend;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Defra.WasteObligations.Api.Tests.Endpoints.Organisations.Prns;

public class SearchPrnsTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private IPrnCommonBackendService PrnCommonBackendService { get; } = Substitute.For<IPrnCommonBackendService>();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.AddTransient<IWasteOrganisationsService>(_ => new FakeWasteOrganisationsService());
        services.AddTransient<IPrnCommonBackendService>(_ => PrnCommonBackendService);
    }

    [Fact]
    public async Task ExportRejectsUnknownOrganisationBeforeReadingPrns()
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);
        var response = await client.GetAsync(
            $"/organisations/{Guid.NewGuid()}/prns/export?obligationYear=2026&fields=number",
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        PrnCommonBackendService
            .DidNotReceive()
            .ExportPrns(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExportMapsEveryFieldInRequestedOrder()
    {
        var org = FakeWasteOrganisationsService.OrganisationId;
        var client = CreateClient(testUser: TestUser.ReadOnly);
        var row = new PrnExportRow(
            "A",
            "PRN",
            "Accepted",
            "Issuer",
            "Recipient",
            "ABC",
            DateTimeOffset.UnixEpoch,
            false,
            2026,
            "Plastic",
            "Process",
            20,
            DateTimeOffset.UnixEpoch.AddDays(1),
            null,
            "Note"
        );
        PrnCommonBackendService
            .ExportPrns(org, 2026, Arg.Any<CancellationToken>())
            .Returns(new[] { row }.ToAsyncEnumerable());
        const string fields =
            "status,number,type,issuedTo,issuedBy,accreditationNumber,issuedAt,decemberWaste,obligationYear,material,recyclingProcess,tonnage,acceptedAt,cancelledAt,issuerNote";

        var response = await client.GetStringAsync(
            $"/organisations/{org}/prns/export?obligationYear=2026&fields={fields}",
            TestContext.Current.CancellationToken
        );

        var lines = response.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be(System.Text.Json.JsonSerializer.Serialize(fields.Split(',')));
        lines[1]
            .Should()
            .Be(
                """["Accepted","A","PRN","Recipient","Issuer","ABC","1970-01-01T00:00:00+00:00",false,2026,"Plastic","Process",20,"1970-01-02T00:00:00+00:00",null,"Note"]"""
            );
    }

    [Theory]
    [InlineData(2022, "number")]
    [InlineData(2051, "status")]
    [InlineData(2026, "number,number")]
    [InlineData(2026, "authorisedBy")]
    [InlineData(2026, "number,")]
    public async Task ExportRejectsInvalidSelection(int year, string fields)
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);
        var response = await client.GetAsync(
            $"/organisations/{FakeWasteOrganisationsService.OrganisationId}/prns/export?obligationYear={year}&fields={fields}",
            TestContext.Current.CancellationToken
        );
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        PrnCommonBackendService
            .DidNotReceive()
            .ExportPrns(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExportStreamsRequestedColumnsInOrderAndReportsCount(bool populated)
    {
        var org = FakeWasteOrganisationsService.OrganisationId;
        var client = CreateClient(testUser: TestUser.ReadOnly);
        var row = new PrnExportRow(
            "A",
            "PRN",
            "Accepted",
            "Issuer",
            "Recipient",
            "ABC",
            DateTimeOffset.UnixEpoch,
            true,
            2026,
            "Plastic",
            null,
            20,
            null,
            null,
            "one\ntwo"
        );
        PrnCommonBackendService
            .ExportPrns(org, 2026, Arg.Any<CancellationToken>())
            .Returns(populated ? new[] { row }.ToAsyncEnumerable() : AsyncEnumerable.Empty<PrnExportRow>());
        var response = await client.GetAsync(
            $"/organisations/{org}/prns/export?obligationYear=2026&fields=tonnage,number,issuerNote,decemberWaste",
            TestContext.Current.CancellationToken
        );
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/x-ndjson");
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var lines = body.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(populated ? 3 : 2);
        lines[0].Should().Be("""["tonnage","number","issuerNote","decemberWaste"]""");
        if (populated)
            lines[1].Should().Be("""[20,"A","one\ntwo",true]""");
        lines[^1].Should().Be(populated ? """{"count":1}""" : """{"count":0}""");
    }

    [Fact]
    public async Task WhenExactObligationYearSpecified_ShouldForwardWithoutStatusRestriction()
    {
        StubSearchResponse([], 0);
        var client = CreateClient(testUser: TestUser.ReadOnly);
        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.ObligationYear(2025))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await VerifyJson(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        await PrnCommonBackendService
            .Received(1)
            .SearchPrns(
                FakeWasteOrganisationsService.OrganisationId,
                Arg.Is<PrnSearchRequest>(x =>
                    x.ObligationYear == 2025 && x.AcceptableIntoYear == null && x.FilterBy == null
                ),
                Arg.Any<CancellationToken>()
            );
    }

    [Theory]
    [InlineData(2022)]
    [InlineData(2051)]
    public async Task Validation_WhenExactObligationYearOutOfRange_ShouldBeBadRequest(int year)
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);
        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.ObligationYear(year))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await VerifyJson(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        await PrnCommonBackendService
            .DidNotReceive()
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhenValid_ShouldReturnPrnsPaged()
    {
        var prn = PrnDataFixture
            .Default()
            .With(x => x.OrganisationId, FakeWasteOrganisationsService.OrganisationId)
            .Create();
        StubSearchResponse([prn], totalItems: 21);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(FakeWasteOrganisationsService.OrganisationId),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<PrnsPaged>(TestContext.Current.CancellationToken);
        result.Should().NotBeNull();
        result.Prns.Should().BeEquivalentTo([PrnFixture.Default().Create()]);
        result.Total.Should().Be(21);
        result.Page.Should().Be(1);
        result.PageSize.Should().Be(20);
        await PrnCommonBackendService
            .Received(1)
            .SearchPrns(
                FakeWasteOrganisationsService.OrganisationId,
                Arg.Is<PrnSearchRequest>(x =>
                    x.Page == 1 && x.PageSize == 20 && x.Search == null && x.FilterBy == null && x.SortBy == null
                ),
                Arg.Any<CancellationToken>()
            );
    }

    [Theory]
    [InlineData("AwaitingAcceptance", "awaiting-all")]
    [InlineData("Accepted", "accepted-all")]
    [InlineData("Rejected", "rejected-all")]
    [InlineData("Cancelled", "cancelled-all")]
    public async Task WhenStatusSpecified_ShouldMapStatusFilter(string status, string filterBy)
    {
        StubSearchResponse([]);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Status(status))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await PrnCommonBackendService
            .Received(1)
            .SearchPrns(
                FakeWasteOrganisationsService.OrganisationId,
                Arg.Is<PrnSearchRequest>(x => x.FilterBy == filterBy),
                Arg.Any<CancellationToken>()
            );
    }

    [Theory]
    [InlineData("Aluminium", "awaiting-aluminium")]
    [InlineData("Glass", "awaiting-glassother")]
    [InlineData("GlassRemelt", "awaiting-glassremelt")]
    [InlineData("Paper", "awaiting-paperfiber")]
    [InlineData("Plastic", "awaiting-plastic")]
    [InlineData("Steel", "awaiting-steel")]
    [InlineData("Wood", "awaiting-wood")]
    public async Task WhenMaterialSpecifiedWithAwaitingAcceptanceStatus_ShouldMapMaterialFilter(
        string material,
        string filterBy
    )
    {
        StubSearchResponse([]);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery
                    .New.Where(EndpointFilter.Status("AwaitingAcceptance"))
                    .Where(EndpointFilter.Material(material))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await PrnCommonBackendService
            .Received(1)
            .SearchPrns(
                FakeWasteOrganisationsService.OrganisationId,
                Arg.Is<PrnSearchRequest>(x => x.FilterBy == filterBy),
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task WhenSearchSpecified_ShouldMapSearch()
    {
        const string search = "PRN123 Acme";
        StubSearchResponse([]);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Search(search))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await PrnCommonBackendService
            .Received(1)
            .SearchPrns(
                FakeWasteOrganisationsService.OrganisationId,
                Arg.Is<PrnSearchRequest>(x => x.Search == search),
                Arg.Any<CancellationToken>()
            );
    }

    [Theory]
    [InlineData("IssuedAtDescending", "date-issued-desc")]
    [InlineData("IssuedAtAscending", "date-issued-asc")]
    [InlineData("TonnageDescending", "tonnage-desc")]
    [InlineData("TonnageAscending", "tonnage-asc")]
    [InlineData("IssuerDescending", "issued-by-desc")]
    [InlineData("IssuerAscending", "issued-by-asc")]
    [InlineData("DecemberWasteDescending", "december-waste-desc")]
    [InlineData("MaterialDescending", "material-desc")]
    [InlineData("MaterialAscending", "material-asc")]
    public async Task WhenSortSpecified_ShouldMapSort(string sort, string sortBy)
    {
        StubSearchResponse([]);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Sort(sort))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await PrnCommonBackendService
            .Received(1)
            .SearchPrns(
                FakeWasteOrganisationsService.OrganisationId,
                Arg.Is<PrnSearchRequest>(x => x.SortBy == sortBy),
                Arg.Any<CancellationToken>()
            );
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("AwaitingCancellation")]
    [InlineData("0")]
    public async Task Validation_WhenStatusInvalid_ShouldBeBadRequest(string status)
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Status(status))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await PrnCommonBackendService
            .DidNotReceive()
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("0")]
    public async Task Validation_WhenSortInvalid_ShouldBeBadRequest(string sort)
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Sort(sort))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await PrnCommonBackendService
            .DidNotReceive()
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("Fibre")]
    [InlineData("0")]
    public async Task Validation_WhenMaterialInvalid_ShouldBeBadRequest(string material)
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery
                    .New.Where(EndpointFilter.Status("AwaitingAcceptance"))
                    .Where(EndpointFilter.Material(material))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await PrnCommonBackendService
            .DidNotReceive()
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Accepted")]
    [InlineData("Rejected")]
    [InlineData("Cancelled")]
    public async Task Validation_WhenMaterialSpecifiedWithNonAwaitingAcceptanceStatus_ShouldBeBadRequest(string status)
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Status(status)).Where(EndpointFilter.Material("Glass"))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await PrnCommonBackendService
            .DidNotReceive()
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Validation_WhenMaterialSpecifiedWithoutStatus_ShouldBeBadRequest()
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Material("Glass"))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await PrnCommonBackendService
            .DidNotReceive()
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhenAcceptableIntoYearSpecified_ShouldPassItToTheBackend()
    {
        const int year = 2027;
        StubSearchResponse([]);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery
                    .New.Where(EndpointFilter.Status("AwaitingAcceptance"))
                    .Where(EndpointFilter.AcceptableIntoYear(year))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await PrnCommonBackendService
            .Received(1)
            .SearchPrns(
                FakeWasteOrganisationsService.OrganisationId,
                Arg.Is<PrnSearchRequest>(x => x.AcceptableIntoYear == year && x.FilterBy == "awaiting-all"),
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task WhenAcceptableIntoYearNotSpecified_ShouldNotFilterByYear()
    {
        StubSearchResponse([]);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Status("AwaitingAcceptance"))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await PrnCommonBackendService
            .Received(1)
            .SearchPrns(
                FakeWasteOrganisationsService.OrganisationId,
                Arg.Is<PrnSearchRequest>(x => x.AcceptableIntoYear == null && x.ObligationYear == null),
                Arg.Any<CancellationToken>()
            );
    }

    [Theory]
    [InlineData(2022)]
    [InlineData(2051)]
    public async Task Validation_WhenAcceptableIntoYearOutOfRange_ShouldBeBadRequest(int year)
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery
                    .New.Where(EndpointFilter.Status("AwaitingAcceptance"))
                    .Where(EndpointFilter.AcceptableIntoYear(year))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await PrnCommonBackendService
            .DidNotReceive()
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Accepted")]
    [InlineData("Rejected")]
    [InlineData("Cancelled")]
    public async Task Validation_WhenAcceptableIntoYearSpecifiedWithNonAwaitingAcceptanceStatus_ShouldBeBadRequest(
        string status
    )
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Status(status)).Where(EndpointFilter.AcceptableIntoYear(2026))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await PrnCommonBackendService
            .DidNotReceive()
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Validation_WhenAcceptableIntoYearSpecifiedWithoutStatus_ShouldBeBadRequest()
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.AcceptableIntoYear(2026))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Validation_WhenPageInvalid_ShouldBeBadRequest(int page)
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Page(page))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Validation_WhenPageSizeInvalid_ShouldBeBadRequest(int pageSize)
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.PageSize(pageSize))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task WhenPageSpecified_ShouldReturnRequestedPagingValues()
    {
        StubSearchResponse([], totalItems: 100);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(
                FakeWasteOrganisationsService.OrganisationId,
                EndpointQuery.New.Where(EndpointFilter.Page(5)).Where(EndpointFilter.PageSize(100))
            ),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<PrnsPaged>(TestContext.Current.CancellationToken);
        result.Should().NotBeNull();
        result.Page.Should().Be(5);
        result.PageSize.Should().Be(100);
        result.Total.Should().Be(100);
        await PrnCommonBackendService
            .Received(1)
            .SearchPrns(
                FakeWasteOrganisationsService.OrganisationId,
                Arg.Is<PrnSearchRequest>(x => x.Page == 5 && x.PageSize == 100),
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task WhenOrganisationNotFound_ShouldBeNotFound()
    {
        StubSearchResponse([]);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(Guid.NewGuid()),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WhenSearchResultRecipientDoesNotMatchOrganisation_ShouldBeNotFound()
    {
        StubSearchResponse([PrnDataFixture.Default().Create()]);
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(FakeWasteOrganisationsService.OrganisationId),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WhenPrnCommonBackendIsUnreachable_ShouldBeInternalServerError()
    {
        PrnCommonBackendService
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PrnSearchResponse>(new HttpRequestException()));
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(FakeWasteOrganisationsService.OrganisationId),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task WhenWriteOnlyUser_ShouldBeForbidden()
    {
        var client = CreateClient(testUser: TestUser.WriteOnly);

        var response = await client.GetAsync(
            Testing.Endpoints.Organisations.Prns.Search(FakeWasteOrganisationsService.OrganisationId),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private void StubSearchResponse(IEnumerable<PrnData> items, int totalItems = 0)
    {
        PrnCommonBackendService
            .SearchPrns(Arg.Any<Guid>(), Arg.Any<PrnSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new PrnSearchResponse { Items = items, TotalItems = totalItems }));
    }
}
