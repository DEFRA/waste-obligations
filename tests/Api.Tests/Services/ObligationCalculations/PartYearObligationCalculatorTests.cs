using AwesomeAssertions;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services.ObligationCalculations;
using Defra.WasteObligations.Api.Services.WastePackaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Defra.WasteObligations.Api.Tests.Services.ObligationCalculations;

public class PartYearObligationCalculatorTests(ApiWebApplicationFactory factory)
    : IClassFixture<ApiWebApplicationFactory>
{
    [Theory]
    [InlineData("PY-01", 2025, 182, "PL", 101, 28, null)]
    [InlineData("PY-02", 2028, 183, "PL", 101, 31, null)]
    [InlineData("PY-04", 2025, 183, "PL", 2, 2, null)]
    [InlineData("PY-05", 2025, 182, "GL", 101, 9, 29)]
    [InlineData("PY-06", 2028, 183, "GL", 101, 9, 32)]
    [InlineData("PY-07-plastic", 2026, 365, "PL", 101, 58, null)]
    [InlineData("PY-07-glass", 2026, 365, "GL", 101, 18, 59)]
    [InlineData("PY-08-plastic", 2026, 1, "PL", 101, 1, null)]
    [InlineData("PY-08-wood", 2026, 1, "WD", 3, 1, null)]
    [InlineData("PY-08g", 2026, 1, "GL", 101, 1, 1)]
    [InlineData("PY-09", 2025, 1, "GL", 101, 1, 1)]
    [InlineData("LY-01", 2028, 365, "PL", 1000, 609, null)]
    [InlineData("LY-02", 2028, 307, "PL", 1000, 512, null)]
    [InlineData("LY-02g", 2028, 307, "GL", 1000, 148, 524)]
    [InlineData("PY-11", 2025, 243, "PL", 663, 244, null)]
    [InlineData("PY-12", 2025, 201, "PL", 663, 202, null)]
    [InlineData("PY-13", 2026, 5, "PL", 128, 2, null)]
    [InlineData("PY-14", 2026, 5, "GL", 125, 1, 2)]
    [InlineData("PY-15", 2028, 61, "PL", 9, 2, null)]
    [InlineData("PY-16", 2025, 245, "PL", 663, 245, null)]
    [InlineData("Legacy-precision-183-days", 2025, 183, "PL", 663, 184, null)]
    [InlineData("Legacy-precision-2-days", 2025, 2, "PL", 663, 3, null)]
    [InlineData("PY-17", 2026, 183, "GL", 110, 11, 33)]
    [InlineData("PY-18-paper", 2026, 183, "PC", 110, 43, null)]
    [InlineData("PY-18-fibre", 2026, 183, "FC", 210, 82, null)]
    [InlineData("Attachment-aluminium", 2025, 183, "AL", 35, 12, null)]
    [InlineData("Attachment-steel", 2025, 183, "ST", 14, 7, null)]
    [InlineData("Attachment-plastic", 2025, 183, "PL", 100, 28, null)]
    [InlineData("Attachment-glass-100", 2025, 183, "GL", 100, 10, 29)]
    [InlineData("Attachment-glass-10", 2025, 183, "GL", 10, 2, 4)]
    [InlineData("E2E-01-glass", 2025, 245, "GL", 31557, 3919, 11757)]
    [InlineData("E2E-02-glass", 2025, 243, "GL", 70, 9, 26)]
    [InlineData("E2E-03-glass", 2025, 245, "GL", 33784, 4196, 12587)]
    [InlineData("E2E-04-glass", 2025, 201, "GL", 23557, 2400, 7201)]
    [InlineData("E2E-01-AL", 2025, 245, "AL", 377, 155, null)]
    [InlineData("E2E-01-FC", 2025, 245, "FC", 1156, 582, null)]
    [InlineData("E2E-01-PC", 2025, 245, "PC", 2052, 1034, null)]
    [InlineData("E2E-01-PL", 2025, 245, "PL", 901, 333, null)]
    [InlineData("E2E-01-WD", 2025, 245, "WD", 883, 268, null)]
    [InlineData("E2E-02-PL", 2025, 243, "PL", 70, 26, null)]
    [InlineData("E2E-03-AL", 2025, 245, "AL", 8197, 3357, null)]
    [InlineData("E2E-03-PC", 2025, 245, "PC", 26667, 13426, null)]
    [InlineData("E2E-03-PL", 2025, 245, "PL", 45455, 16782, null)]
    [InlineData("E2E-03-ST", 2025, 245, "ST", 37500, 20137, null)]
    [InlineData("E2E-03-WD", 2025, 245, "WD", 26667, 8056, null)]
    [InlineData("E2E-04-AL", 2025, 201, "AL", 0, 0, null)]
    [InlineData("E2E-04-FC", 2025, 201, "FC", 16, 7, null)]
    [InlineData("E2E-04-PC", 2025, 201, "PC", 1870, 773, null)]
    [InlineData("E2E-04-PL", 2025, 201, "PL", 901, 274, null)]
    [InlineData("E2E-04-WD", 2025, 201, "WD", 3, 2, null)]
    public void Joiner_ShouldMatchApprovedExamples(
        string example,
        int year,
        int days,
        string material,
        int tonnes,
        int expected,
        int? expectedRemelt
    )
    {
        var producer = Producer(material, tonnes) with
        {
            Events =
            [
                new()
                {
                    Code = 2,
                    Action = EventAction.Joined,
                    Date = new DateOnly(year, 12, 31).AddDays(1 - days),
                },
            ],
        };
        var result = Calculator().Calculate(Submission(producer), year).Producers.Single();

        result.DaysObligated.Should().Be(days, example);
        var expectedTonnes = expectedRemelt is null ? new long[] { expected } : [expected, expectedRemelt.Value];
        result.Materials.Select(x => x.ObligationTonnes).Should().Equal(expectedTonnes, example);
        result.Events.Single().Date.Should().Be(producer.Events.Single().Date);
    }

    [Theory]
    [InlineData(ObligationSubmitterType.DirectRegistrant)]
    [InlineData(ObligationSubmitterType.ComplianceScheme)]
    public void Code03_ShouldRetainIndependentProducersAndAttachmentTotals(ObligationSubmitterType type)
    {
        var holding = Producer("PL", 40) with
        {
            Materials =
            [
                new() { MaterialCode = "PL", Kilograms = 40_000 },
                new() { MaterialCode = "WD", Kilograms = 30_000 },
            ],
        };
        var child = Producer("PL", 70) with
        {
            Materials =
            [
                new() { MaterialCode = "PL", Kilograms = 70_000 },
                new() { MaterialCode = "WD", Kilograms = 22_000 },
            ],
            Events =
            [
                new()
                {
                    Code = 3,
                    Action = EventAction.Joined,
                    Date = new DateOnly(2025, 7, 2),
                },
            ],
        };
        var result = Calculator().Calculate(Submission(holding, child) with { SubmitterType = type }, 2025);

        result.Producers.Select(x => x.DaysObligated).Should().Equal(365, 183);
        result.Producers[0].Materials.Select(x => x.ObligationTonnes).Should().Equal(22, 14);
        result.Producers[1].Materials.Select(x => x.ObligationTonnes).Should().Equal(20, 6);
        result
            .Producers.SelectMany(x => x.Materials)
            .Where(x => x.MaterialCode == "PL")
            .Sum(x => x.ObligationTonnes)
            .Should()
            .Be(42);
        result
            .Producers.SelectMany(x => x.Materials)
            .Where(x => x.MaterialCode == "WD")
            .Sum(x => x.ObligationTonnes)
            .Should()
            .Be(20);
    }

    [Theory]
    [InlineData(2026, 365)]
    [InlineData(2028, 366)]
    public void NoQualifyingJoin_ShouldKeepFullYearAndOnlyRetainCodes02And03(int year, int days)
    {
        var producer = Producer("PL", 100);
        var leaver = new LeaverJoinerEvent
        {
            Code = 2,
            Action = EventAction.Left,
            Date = new DateOnly(year, 7, 1),
        };
        var unrelatedJoin = leaver with { Code = 1, Action = EventAction.Joined };
        var result = Calculator()
            .Calculate(
                Submission(
                    producer,
                    producer with
                    {
                        ProducerOrganisationId = Guid.NewGuid(),
                        Events = [leaver, unrelatedJoin],
                    }
                ),
                year
            );

        result.Producers.Should().OnlyContain(x => x.DaysObligated == days);
        result.Producers[0].Materials.Should().BeEquivalentTo(result.Producers[1].Materials);
        result.Producers[0].Events.Should().BeEmpty();
        result.Producers[1].Events.Should().ContainSingle().Which.Should().BeEquivalentTo(leaver);
    }

    [Fact]
    public void MultipleUnrelatedJoins_ShouldCalculateFullYear()
    {
        var producer = Producer("PL", 100) with
        {
            Events =
            [
                new()
                {
                    Code = 1,
                    Action = EventAction.Joined,
                    Date = new DateOnly(2026, 1, 1),
                },
                new()
                {
                    Code = 13,
                    Action = EventAction.Left,
                    Date = new DateOnly(2026, 3, 1),
                },
                new()
                {
                    Code = 1,
                    Action = EventAction.Joined,
                    Date = new DateOnly(2026, 4, 1),
                },
            ],
        };
        var result = Calculator().Calculate(Submission(producer), 2026).Producers.Single();

        result.DaysObligated.Should().Be(365);
        result.Events.Should().BeEmpty();
        result.Materials.Single().ObligationTonnes.Should().Be(57);
    }

    [Theory]
    [InlineData(false, 365, 57)]
    [InlineData(true, 184, 29)]
    public void UndatedJoin_ShouldBeIgnored(bool includeDatedJoin, int days, long tonnes)
    {
        var undated = new LeaverJoinerEvent
        {
            Code = 2,
            Action = EventAction.Joined,
            Date = null,
        };
        var dated = new LeaverJoinerEvent
        {
            Code = 3,
            Action = EventAction.Joined,
            Date = new DateOnly(2026, 7, 1),
        };
        var producer = Producer("PL", 100) with { Events = includeDatedJoin ? [undated, dated] : [undated] };

        var result = Calculator().Calculate(Submission(producer), 2026).Producers.Single();

        result.DaysObligated.Should().Be(days);
        result.Materials.Single().ObligationTonnes.Should().Be(tonnes);
        result.Events.Should().HaveCount(includeDatedJoin ? 1 : 0);
    }

    [Fact]
    public void NullEvents_ShouldCalculateFullYearLikeEmptyEvents()
    {
        var producer = Producer("PL", 100);
        var submission = Submission(producer);
        var empty = Calculator().Calculate(submission, 2026).Producers.Single();
        var withNull = Calculator()
            .Calculate(submission with { Producers = [producer with { Events = null! }] }, 2026)
            .Producers.Single();

        withNull.DaysObligated.Should().Be(365);
        withNull.Events.Should().BeEmpty();
        withNull.Materials.Should().BeEquivalentTo(empty.Materials);
    }

    [Fact]
    public void DiscardedEventChanges_ShouldNotCreateNewVersion()
    {
        var producer = Producer("PL", 100) with
        {
            Events =
            [
                new()
                {
                    Code = 2,
                    Action = EventAction.Left,
                    Date = new DateOnly(2026, 3, 1),
                },
                new()
                {
                    Code = 1,
                    Action = EventAction.Joined,
                    Date = new DateOnly(2026, 4, 1),
                },
            ],
        };
        var submission = Submission(producer);
        var current = Calculator().Calculate(submission, 2026);
        var changed = producer with
        {
            Events = [producer.Events[0], producer.Events[1] with { Code = 4, Date = new DateOnly(2026, 5, 1) }],
        };
        var incoming = Calculator().Calculate(submission with { Producers = [changed] }, 2026);

        incoming.RequiresNewVersion(current).Should().BeFalse();
    }

    [Theory]
    [InlineData(2, 2025, 12, 31)]
    [InlineData(3, 2027, 1, 1)]
    [InlineData(2, 2024, 11, 12)]
    [InlineData(3, 2024, 11, 13)]
    public void JoinOutsideObligationYear_ShouldCalculateFullYear(int code, int year, int month, int day)
    {
        var producer = Producer("PL", 100);
        var joined = new LeaverJoinerEvent
        {
            Code = code,
            Action = EventAction.Joined,
            Date = new DateOnly(year, month, day),
        };

        var result = Calculator().Calculate(Submission(producer with { Events = [joined] }), 2026).Producers.Single();

        result.DaysObligated.Should().Be(365);
        result.Events.Should().BeEmpty();
        result
            .Materials.Should()
            .BeEquivalentTo(Calculator().Calculate(Submission(producer), 2026).Producers.Single().Materials);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void QualifyingJoinWithUnrelatedJoins_ShouldProrate(int code)
    {
        var producer = Producer("PL", 100) with
        {
            Events =
            [
                new()
                {
                    Code = 1,
                    Action = EventAction.Joined,
                    Date = new DateOnly(2026, 1, 1),
                },
                new()
                {
                    Code = code,
                    Action = EventAction.Joined,
                    Date = new DateOnly(2026, 7, 1),
                },
                new()
                {
                    Code = 1,
                    Action = EventAction.Joined,
                    Date = new DateOnly(2026, 8, 1),
                },
            ],
        };

        var result = Calculator().Calculate(Submission(producer), 2026).Producers.Single();

        result.DaysObligated.Should().Be(184);
        result.Materials.Single().ObligationTonnes.Should().Be(29);
        result.Events.Should().ContainSingle().Which.Code.Should().Be(code);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void HistoricalAndCurrentYearJoinsWithSameCode_ShouldProrateOnlyFromCurrentJoin(int code)
    {
        var historical = new LeaverJoinerEvent
        {
            Code = code,
            Action = EventAction.Joined,
            Date = new DateOnly(2024, 3, 1),
        };
        var current = historical with { Date = new DateOnly(2026, 7, 1) };
        var producer = Producer("PL", 100) with { Events = [historical, current] };

        var result = Calculator().Calculate(Submission(producer), 2026).Producers.Single();

        result.Events.Should().ContainSingle().Which.Should().BeEquivalentTo(current);
        result.DaysObligated.Should().Be(184);
        result.Materials.Single().ObligationTonnes.Should().Be(29);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void MultipleQualifyingJoinedEvents_ShouldThrow(int secondCode)
    {
        var joined = new LeaverJoinerEvent
        {
            Code = 2,
            Action = EventAction.Joined,
            Date = new DateOnly(2026, 7, 1),
        };
        var producer = Producer("PL", 100) with { Events = [joined, joined with { Code = secondCode }] };
        var act = () => Calculator().Calculate(Submission(producer), 2026);

        act.Should().Throw<ArgumentException>().WithMessage("*multiple Joined*");
    }

    private ObligationCalculator Calculator() =>
        new(factory.Services.GetRequiredService<IOptions<ObligationCalculationOptions>>(), new FakeTimeProvider());

    private static ProducerPackaging Producer(string material, long tonnes) =>
        new()
        {
            ProducerOrganisationId = Guid.NewGuid(),
            Materials = [new() { MaterialCode = material, Kilograms = tonnes * 1000 }],
        };

    private static ApprovedSubmission Submission(params ProducerPackaging[] producers) =>
        new()
        {
            SubmitterOrganisationId = Guid.NewGuid(),
            SubmitterType = ObligationSubmitterType.DirectRegistrant,
            Producers = producers,
        };
}
