using AutoFixture;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Data;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services;
using Defra.WasteObligations.Api.Services.OrganisationEligibility;
using Defra.WasteObligations.Testing;
using Defra.WasteObligations.Testing.Fixtures.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MongoDB.Bson;
using OrganisationComplianceDeclarationEligibilityEntity = Defra.WasteObligations.Api.Data.Entities.OrganisationComplianceDeclarationEligibility;

namespace Defra.WasteObligations.Api.IntegrationTests.Services;

public class UnsubmittedOrganisationsServiceTests : IntegrationTestBase
{
    private readonly FakeTimeProvider _timeProvider = new(new DateTimeOffset(2026, 8, 27, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Search_WhenReady_ShouldReturnOnlyEligibleRowsAndApplySortingAndPaging()
    {
        const string generation = "generation";
        var alpha = Guid.NewGuid();
        var beta = Guid.NewGuid();
        var submitted = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(alpha, generation, "Alpha Packaging", "100001"),
                Eligibility(beta, generation, "Beta Packaging", "100002"),
                Eligibility(submitted, generation, "Submitted Packaging", "100003") with
                {
                    IsVisibleInUnsubmittedView = false,
                },
                Eligibility(Guid.NewGuid(), generation, "Cancelled Packaging", "100004") with
                {
                    RegistrationStatus = OrganisationRegistrationStatus.Cancelled,
                    IsVisibleInUnsubmittedView = false,
                },
                Eligibility(Guid.NewGuid(), generation, "Unresolved Packaging", null) with
                {
                    ReferenceNumberResolutionState = OrganisationReferenceNumberResolutionState.Pending,
                    IsVisibleInUnsubmittedView = false,
                },
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var descending = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            [
                new UnsubmittedOrganisationSort
                {
                    Field = UnsubmittedOrganisationSortField.Name,
                    Direction = UnsubmittedOrganisationSortDirection.Descending,
                },
            ],
            page: 1,
            pageSize: 1,
            TestContext.Current.CancellationToken
        );
        var ascendingSecondPage = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            null,
            page: 2,
            pageSize: 1,
            TestContext.Current.CancellationToken
        );

        descending.Total.Should().Be(2);
        descending.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(beta);
        descending.Rows.Single().ReferenceNumber.Should().Be("100002");
        ascendingSecondPage.Total.Should().Be(2);
        ascendingSecondPage.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(beta);
    }

    [Fact]
    public async Task Search_WhenNoEligibleRows_ShouldReturnAnEmptyPage()
    {
        await SetReadySnapshot("generation");
        var subject = CreateSubject();

        var result = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        result.Rows.Should().BeEmpty();
        result.Total.Should().Be(0);
    }

    [Fact]
    public async Task Search_WhenYearAndRegistrationTypeAreOptional_ShouldApplyOnlyTheProvidedFilters()
    {
        const string generation = "generation";
        var directCurrentYear = Guid.NewGuid();
        var schemeCurrentYear = Guid.NewGuid();
        var directHistoricYear = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(directCurrentYear, generation, "Alpha Packaging", "100001"),
                Eligibility(schemeCurrentYear, generation, "Bravo Scheme", "200001") with
                {
                    RegistrationType = RegistrationType.ComplianceScheme,
                },
                Eligibility(directHistoricYear, generation, "Charlie Packaging", "100002") with
                {
                    ObligationYear = 2025,
                },
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var allRows = await Search(
            subject,
            null,
            [],
            null,
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );
        var currentYearRows = await Search(
            subject,
            2026,
            [],
            null,
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );
        var schemeRows = await Search(
            subject,
            null,
            [RegistrationType.ComplianceScheme],
            null,
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );
        var bothRegistrationTypes = await Search(
            subject,
            null,
            [RegistrationType.DirectProducer, RegistrationType.ComplianceScheme],
            null,
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        allRows
            .Rows.Select(x => x.OrganisationId)
            .Should()
            .Equal(directCurrentYear, schemeCurrentYear, directHistoricYear);
        currentYearRows.Rows.Select(x => x.OrganisationId).Should().Equal(directCurrentYear, schemeCurrentYear);
        schemeRows.Rows.Select(x => x.OrganisationId).Should().ContainSingle().Which.Should().Be(schemeCurrentYear);
        bothRegistrationTypes
            .Rows.Select(x => x.OrganisationId)
            .Should()
            .Equal(directCurrentYear, schemeCurrentYear, directHistoricYear);
    }

    [Fact]
    public async Task Search_WhenFilteringByBusinessCountry_ShouldReturnMatchingRows()
    {
        const string generation = "generation";
        var walesOrganisationId = Guid.NewGuid();
        var legacyOrganisationId = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(walesOrganisationId, generation, "Wales Packaging", "100001") with
                {
                    BusinessCountry = "GB-WLS",
                },
                Eligibility(Guid.NewGuid(), generation, "England Packaging", "100002") with
                {
                    BusinessCountry = "GB-ENG",
                },
                Eligibility(legacyOrganisationId, generation, "Legacy Packaging", "100003"),
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var result = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            null,
            businessCountry: "GB-WLS",
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        result.Total.Should().Be(1);
        result.Rows.Should().ContainSingle().Which.BusinessCountry.Should().Be("GB-WLS");
        result.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(walesOrganisationId);
        result.Rows.Should().NotContain(x => x.OrganisationId == legacyOrganisationId);
    }

    [Fact]
    public async Task Search_WhenSearchMatchesNameOrReference_ShouldReturnCaseInsensitivePartialMatches()
    {
        const string generation = "generation";
        var nameMatchOrganisationId = Guid.NewGuid();
        var referenceMatchOrganisationId = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(nameMatchOrganisationId, generation, "Alpha Packaging", "100001"),
                Eligibility(Guid.NewGuid(), generation, "Bravo Scheme", "100002", tradingName: "Northern Operator"),
                Eligibility(referenceMatchOrganisationId, generation, "Charlie Recycling", "100003"),
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var nameResult = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            "PHA PAC",
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );
        var referenceResult = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            "0003",
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        nameResult.Total.Should().Be(1);
        nameResult.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(nameMatchOrganisationId);
        referenceResult.Total.Should().Be(1);
        referenceResult.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(referenceMatchOrganisationId);
    }

    [Fact]
    public async Task Search_WhenSearchMatchesTradingName_ShouldReturnCaseInsensitivePartialMatches()
    {
        const string generation = "generation";
        var tradingNameMatchOrganisationId = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(
                    tradingNameMatchOrganisationId,
                    generation,
                    "Bravo Scheme",
                    "100001",
                    tradingName: "Northern Operator"
                ),
                Eligibility(Guid.NewGuid(), generation, "Charlie Packaging", "100002"),
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var result = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            "NORTHERN",
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        result.Total.Should().Be(1);
        result.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(tradingNameMatchOrganisationId);
    }

    [Fact]
    public async Task Search_WhenSearchMatchesSchemeOperatorName_ShouldReturnCaseInsensitivePartialMatches()
    {
        const string generation = "generation";
        var schemeOperatorMatchOrganisationId = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(
                    schemeOperatorMatchOrganisationId,
                    generation,
                    "Bravo Scheme",
                    "200001",
                    schemeOperatorName: "Bravo Operator Ltd"
                ) with
                {
                    RegistrationType = RegistrationType.ComplianceScheme,
                },
                Eligibility(Guid.NewGuid(), generation, "Charlie Packaging", "100002"),
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var result = await Search(
            subject,
            2026,
            [],
            "bravo operator",
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        result.Total.Should().Be(1);
        result.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(schemeOperatorMatchOrganisationId);
    }

    [Fact]
    public async Task Search_ShouldReturnMetricsStoredOnTheEligibilityRows()
    {
        const string generation = "generation";
        var readyOrganisationId = Guid.NewGuid();
        var failedOrganisationId = Guid.NewGuid();
        var staleOrganisationId = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(readyOrganisationId, generation, "Ready Packaging", "100001") with
                {
                    RecyclingObligationsMet = true,
                    ObligationCoveragePercentage = 80,
                },
                Eligibility(failedOrganisationId, generation, "Failed Packaging", "100002") with
                {
                    RecyclingObligationsMet = false,
                    ObligationCoveragePercentage = 40,
                },
                Eligibility(staleOrganisationId, generation, "Stale Packaging", "100003") with
                {
                    RecyclingObligationsMet = true,
                    ObligationCoveragePercentage = 60,
                },
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var result = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        result.Total.Should().Be(3);
        var rows = result.Rows.ToDictionary(x => x.OrganisationId);
        rows[readyOrganisationId].RecyclingObligationsMet.Should().BeTrue();
        rows[readyOrganisationId].ObligationCoveragePercentage.Should().Be(80);
        rows[failedOrganisationId].RecyclingObligationsMet.Should().BeFalse();
        rows[failedOrganisationId].ObligationCoveragePercentage.Should().Be(40);
        rows[staleOrganisationId].RecyclingObligationsMet.Should().BeTrue();
        rows[staleOrganisationId].ObligationCoveragePercentage.Should().Be(60);
    }

    [Fact]
    public async Task Search_WhenRecyclingObligationsStatusIsUnknown_ShouldLeaveTheOrganisationOut()
    {
        const string generation = "generation";
        var metOrganisationId = Guid.NewGuid();
        var notMetOrganisationId = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(metOrganisationId, generation, "Met Packaging", "100001") with
                {
                    RecyclingObligationsMet = true,
                },
                Eligibility(notMetOrganisationId, generation, "Not Met Packaging", "100002") with
                {
                    RecyclingObligationsMet = false,
                },
                Eligibility(Guid.NewGuid(), generation, "Unknown Packaging", "100003") with
                {
                    RecyclingObligationsMet = null,
                },
                Eligibility(Guid.NewGuid(), generation, "Unknown Packaging Two", "100004") with
                {
                    RecyclingObligationsMet = null,
                },
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var firstPage = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            null,
            page: 1,
            pageSize: 1,
            TestContext.Current.CancellationToken
        );
        var secondPage = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            null,
            page: 2,
            pageSize: 1,
            TestContext.Current.CancellationToken
        );
        var searched = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            "Packaging",
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        firstPage.Total.Should().Be(2);
        firstPage.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(metOrganisationId);
        secondPage.Total.Should().Be(2);
        secondPage.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(notMetOrganisationId);
        searched.Total.Should().Be(2);
        searched.Rows.Select(x => x.OrganisationId).Should().BeEquivalentTo([metOrganisationId, notMetOrganisationId]);
    }

    [Fact]
    public async Task Search_WhenRowsHaveDifferentSortValues_ShouldUseTheRequestedIndexedOrder()
    {
        const string generation = "generation";
        var alpha = Guid.NewGuid();
        var bravo = Guid.NewGuid();
        var charlie = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(alpha, generation, "Alpha Packaging", "100003") with
                {
                    RecyclingObligationsMet = true,
                    ObligationCoveragePercentage = 40,
                },
                Eligibility(bravo, generation, "Bravo Packaging", "100001") with
                {
                    RecyclingObligationsMet = false,
                    ObligationCoveragePercentage = 80,
                },
                Eligibility(charlie, generation, "Charlie Packaging", "100002") with
                {
                    RecyclingObligationsMet = true,
                    ObligationCoveragePercentage = 60,
                },
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var byReference = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            [
                new UnsubmittedOrganisationSort
                {
                    Field = UnsubmittedOrganisationSortField.ReferenceNumber,
                    Direction = UnsubmittedOrganisationSortDirection.Ascending,
                },
            ],
            page: 1,
            pageSize: 3,
            TestContext.Current.CancellationToken
        );
        var byRecycling = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            [
                new UnsubmittedOrganisationSort
                {
                    Field = UnsubmittedOrganisationSortField.RecyclingObligationsMet,
                    Direction = UnsubmittedOrganisationSortDirection.Ascending,
                },
            ],
            page: 1,
            pageSize: 3,
            TestContext.Current.CancellationToken
        );
        var byPercentage = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            [
                new UnsubmittedOrganisationSort
                {
                    Field = UnsubmittedOrganisationSortField.ObligationCoveragePercentage,
                    Direction = UnsubmittedOrganisationSortDirection.Descending,
                },
            ],
            page: 1,
            pageSize: 3,
            TestContext.Current.CancellationToken
        );

        byReference.Rows.Select(x => x.OrganisationId).Should().Equal(bravo, charlie, alpha);
        byRecycling.Rows.Select(x => x.OrganisationId).Should().Equal(bravo, alpha, charlie);
        byPercentage.Rows.Select(x => x.OrganisationId).Should().Equal(bravo, charlie, alpha);
    }

    [Fact]
    public async Task Search_WhenMultipleSortFieldsAreRequested_ShouldApplyThemInPriorityOrder()
    {
        const string generation = "generation";
        var alpha = Guid.NewGuid();
        var bravo = Guid.NewGuid();
        var charlie = Guid.NewGuid();
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                Eligibility(alpha, generation, "Alpha Packaging", "100003") with
                {
                    ObligationCoveragePercentage = 80,
                },
                Eligibility(bravo, generation, "Bravo Packaging", "100001") with
                {
                    ObligationCoveragePercentage = 80,
                },
                Eligibility(charlie, generation, "Charlie Packaging", "100002") with
                {
                    ObligationCoveragePercentage = 60,
                },
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var subject = CreateSubject();

        var result = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            [
                new UnsubmittedOrganisationSort
                {
                    Field = UnsubmittedOrganisationSortField.ObligationCoveragePercentage,
                    Direction = UnsubmittedOrganisationSortDirection.Descending,
                },
                new UnsubmittedOrganisationSort
                {
                    Field = UnsubmittedOrganisationSortField.ReferenceNumber,
                    Direction = UnsubmittedOrganisationSortDirection.Ascending,
                },
            ],
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        result.Rows.Select(x => x.OrganisationId).Should().Equal(bravo, alpha, charlie);
    }

    [Theory]
    [InlineData("referenceNumber", "Generation_IsVisibleInUnsubmittedView_ReferenceNumber_Name_OrganisationId")]
    [InlineData(
        "recyclingObligationsMet",
        "Generation_IsVisibleInUnsubmittedView_RecyclingObligationsMet_Name_OrganisationId"
    )]
    [InlineData(
        "obligationCoveragePercentage",
        "Generation_IsVisibleInUnsubmittedView_ObligationCoveragePercentage_Name_OrganisationId"
    )]
    public async Task SearchPlan_WhenUsingAnObligationSort_ShouldUseTheDedicatedIndex(
        string sortField,
        string indexName
    )
    {
        const string generation = "generation";
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertOneAsync(
            Eligibility(Guid.NewGuid(), generation, "Alpha Packaging", "100001"),
            cancellationToken: TestContext.Current.CancellationToken
        );
        var command = new BsonDocument
        {
            ["explain"] = new BsonDocument
            {
                ["find"] = nameof(OrganisationComplianceDeclarationEligibility),
                ["filter"] = new BsonDocument
                {
                    ["generation"] = generation,
                    ["obligationYear"] = 2026,
                    ["registrationType"] = (int)RegistrationType.DirectProducer,
                    ["isVisibleInUnsubmittedView"] = true,
                },
                ["sort"] = new BsonDocument
                {
                    [sortField] = 1,
                    ["name"] = 1,
                    ["organisationId"] = 1,
                },
            },
            ["verbosity"] = "queryPlanner",
        };

        var plan = await GetMongoDatabase()
            .RunCommandAsync<BsonDocument>(command, cancellationToken: TestContext.Current.CancellationToken);
        var renderedWinningPlan = plan["queryPlanner"]["winningPlan"].ToJson();

        renderedWinningPlan.Should().Contain(indexName);
        renderedWinningPlan.Should().NotContain("\"stage\" : \"SORT\"");
    }

    [Fact]
    public async Task SearchPlan_WhenScopeFiltersAreOmitted_ShouldUseTheDefaultSortIndex()
    {
        const string generation = "generation";
        const string indexName = "Generation_IsVisibleInUnsubmittedView_Name_OrganisationId";
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertOneAsync(
            Eligibility(Guid.NewGuid(), generation, "Alpha Packaging", "100001"),
            cancellationToken: TestContext.Current.CancellationToken
        );
        var command = new BsonDocument
        {
            ["explain"] = new BsonDocument
            {
                ["find"] = nameof(OrganisationComplianceDeclarationEligibility),
                ["filter"] = new BsonDocument { ["generation"] = generation, ["isVisibleInUnsubmittedView"] = true },
                ["sort"] = new BsonDocument { ["name"] = 1, ["organisationId"] = 1 },
            },
            ["verbosity"] = "queryPlanner",
        };

        var plan = await GetMongoDatabase()
            .RunCommandAsync<BsonDocument>(command, cancellationToken: TestContext.Current.CancellationToken);
        var renderedWinningPlan = plan["queryPlanner"]["winningPlan"].ToJson();

        renderedWinningPlan.Should().Contain(indexName);
        renderedWinningPlan.Should().NotContain("\"stage\" : \"SORT\"");
    }

    [Fact]
    public async Task SearchPlan_WhenFilteringByBusinessCountry_ShouldUseTheBusinessCountryIndex()
    {
        const string generation = "generation";
        const string indexName = "Generation_IsVisibleInUnsubmittedView_BusinessCountry_Name_OrganisationId";
        await SetReadySnapshot(generation);
        await OrganisationComplianceDeclarationEligibilities.InsertManyAsync(
            [
                .. Enumerable
                    .Range(0, 100)
                    .Select(_ =>
                        Eligibility(Guid.NewGuid(), generation, "England Packaging", "100001") with
                        {
                            BusinessCountry = "GB-ENG",
                        }
                    ),
                Eligibility(Guid.NewGuid(), generation, "Wales Packaging", "100002") with
                {
                    BusinessCountry = "GB-WLS",
                },
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        var command = new BsonDocument
        {
            ["explain"] = new BsonDocument
            {
                ["find"] = nameof(OrganisationComplianceDeclarationEligibility),
                ["filter"] = new BsonDocument
                {
                    ["generation"] = generation,
                    ["isVisibleInUnsubmittedView"] = true,
                    ["businessCountry"] = "GB-WLS",
                },
                ["sort"] = new BsonDocument { ["name"] = 1, ["organisationId"] = 1 },
            },
            ["verbosity"] = "queryPlanner",
        };

        var plan = await GetMongoDatabase()
            .RunCommandAsync<BsonDocument>(command, cancellationToken: TestContext.Current.CancellationToken);
        var renderedWinningPlan = plan["queryPlanner"]["winningPlan"].ToJson();

        renderedWinningPlan.Should().Contain(indexName);
        renderedWinningPlan.Should().NotContain("\"stage\" : \"SORT\"");
    }

    [Fact]
    public async Task Search_WhenNoActiveGeneration_ShouldReturnAnEmptyPageAndLogAWarning()
    {
        var logger = new RecordingLogger<UnsubmittedOrganisationsService>();
        var subject = CreateSubject(logger);

        var result = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        result.Rows.Should().BeEmpty();
        result.Total.Should().Be(0);
        logger
            .Entries.Should()
            .ContainSingle(x =>
                x.Level == LogLevel.Warning
                && x.Message == "Unsubmitted organisation query has no active organisation generation"
            );
    }

    [Fact]
    public async Task Search_WhenActiveGenerationIsStale_ShouldReturnItsDataAndLogAnError()
    {
        const string generation = "stale-generation";
        var organisationId = Guid.NewGuid();
        var verifiedAt = _timeProvider.GetUtcNow().UtcDateTime.AddHours(-3);
        await OrganisationEligibilitySnapshots.InsertOneAsync(
            new OrganisationEligibilitySnapshot
            {
                Id = OrganisationEligibilitySnapshot.SnapshotId,
                ActiveGeneration = generation,
                ActiveContentFingerprint = "fingerprint",
                ActiveRowCount = 1,
                ActiveGenerationPromotedAt = verifiedAt,
                LastVerifiedAt = verifiedAt,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
        await OrganisationComplianceDeclarationEligibilities.InsertOneAsync(
            Eligibility(organisationId, generation, "Alpha Packaging", "100001"),
            cancellationToken: TestContext.Current.CancellationToken
        );
        var logger = new RecordingLogger<UnsubmittedOrganisationsService>();
        var subject = CreateSubject(logger);

        var result = await Search(
            subject,
            2026,
            [RegistrationType.DirectProducer],
            null,
            null,
            page: 1,
            pageSize: 20,
            TestContext.Current.CancellationToken
        );

        result.Total.Should().Be(1);
        result.Rows.Should().ContainSingle().Which.OrganisationId.Should().Be(organisationId);
        logger
            .Entries.Should()
            .ContainSingle(x =>
                x.Level == LogLevel.Error
                && x.Message.StartsWith(
                    "Unsubmitted organisation query is using an organisation generation last verified at"
                )
            );
    }

    private UnsubmittedOrganisationsService CreateSubject(ILogger<UnsubmittedOrganisationsService>? logger = null) =>
        new(
            new MongoDbContext(
                GetMongoApplicationDatabase(),
                Options.Create(new MongoDbOptions()),
                NullLogger<MongoDbContext>.Instance
            ),
            Options.Create(new OrganisationEligibilityOptions { MaximumAllowedStaleness = TimeSpan.FromHours(2) }),
            _timeProvider,
            logger ?? NullLogger<UnsubmittedOrganisationsService>.Instance
        );

    private async Task SetReadySnapshot(string generation)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await OrganisationEligibilitySnapshots.InsertOneAsync(
            new OrganisationEligibilitySnapshot
            {
                Id = OrganisationEligibilitySnapshot.SnapshotId,
                ActiveGeneration = generation,
                ActiveContentFingerprint = "fingerprint",
                ActiveRowCount = 1,
                ActiveGenerationPromotedAt = now,
                LastVerifiedAt = now,
            },
            cancellationToken: TestContext.Current.CancellationToken
        );
    }

    private static Task<UnsubmittedOrganisationSearchResult> Search(
        UnsubmittedOrganisationsService subject,
        int? obligationYear,
        IReadOnlyCollection<RegistrationType>? registrationTypes,
        string? search,
        IReadOnlyCollection<UnsubmittedOrganisationSort>? sort,
        int page,
        int pageSize,
        CancellationToken cancellationToken
    ) =>
        Search(
            subject,
            obligationYear,
            registrationTypes,
            search,
            sort,
            businessCountry: null,
            page,
            pageSize,
            cancellationToken
        );

    private static Task<UnsubmittedOrganisationSearchResult> Search(
        UnsubmittedOrganisationsService subject,
        int? obligationYear,
        IReadOnlyCollection<RegistrationType>? registrationTypes,
        string? search,
        IReadOnlyCollection<UnsubmittedOrganisationSort>? sort,
        string? businessCountry,
        int page,
        int pageSize,
        CancellationToken cancellationToken
    ) =>
        subject.Search(
            new UnsubmittedOrganisationSearchQuery
            {
                ObligationYear = obligationYear,
                RegistrationTypes = registrationTypes,
                BusinessCountry = businessCountry,
                Search = search,
                Sort = sort,
            },
            page,
            pageSize,
            cancellationToken
        );

    private static OrganisationComplianceDeclarationEligibilityEntity Eligibility(
        Guid organisationId,
        string generation,
        string name,
        string? referenceNumber,
        string? tradingName = null,
        string? schemeOperatorName = null
    ) =>
        OrganisationComplianceDeclarationEligibilityFixture
            .Default(organisationId)
            .With(x => x.Generation, generation)
            .With(x => x.Name, name)
            .With(x => x.TradingName, tradingName)
            .With(x => x.SchemeOperatorName, schemeOperatorName)
            .With(x => x.ReferenceNumber, referenceNumber)
            .With(x => x.SourceFingerprint, name)
            .With(x => x.RecyclingObligationsMet, true)
            .Create();
}
