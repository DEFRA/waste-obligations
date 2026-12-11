using System.Diagnostics.Metrics;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Utils.Metrics;
using Microsoft.Extensions.DependencyInjection;
using ApiMetrics = Defra.WasteObligations.Api.Utils.Metrics.Metrics;

namespace Defra.WasteObligations.Api.Tests.Utils.Metrics;

public class ObligationComparisonMetricsTests
{
    [Fact]
    public void RecordIncompleteReason_WhenReasonIsUnknown_RejectsIt()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var subject = new ObligationComparisonMetrics(services.GetRequiredService<IMeterFactory>());

        var act = () => subject.RecordIncompleteReason((ObligationComparisonIncompleteReason)999);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("reason");
    }

    [Fact]
    public void RecordIncompleteReason_EmitsBoundedReason()
    {
        using var measurements = new TestMetricCollector<long>(
            ApiMetrics.MeterName,
            ApiMetrics.Names.ObligationCalculationComparisonIncompleteReason
        );
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var subject = new ObligationComparisonMetrics(services.GetRequiredService<IMeterFactory>());

        subject.RecordIncompleteReason(ObligationComparisonIncompleteReason.MissingMaterialData);
        subject.RecordIncompleteReason(ObligationComparisonIncompleteReason.ProcessingFailure);

        var samples = measurements.GetMeasurementSnapshot();
        samples
            .Select(x => x.Tags[ApiMetrics.Tags.Outcome])
            .Should()
            .Equal("missing_material_data", "processing_failure");
        samples.Should().OnlyContain(x => x.Value == 1 && x.Tags.Count == 1);
    }

    [Fact]
    public void Record_EmitsCountWithBoundedDimensions()
    {
        using var measurements = new TestMetricCollector<long>(
            ApiMetrics.MeterName,
            ApiMetrics.Names.ObligationCalculationComparisonOutcome
        );
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var subject = new ObligationComparisonMetrics(services.GetRequiredService<IMeterFactory>());

        subject.Record(ObligationComparisonOutcome.Matching, true, ObligationSubmitterType.DirectRegistrant);
        subject.Record(ObligationComparisonOutcome.Different, false, ObligationSubmitterType.ComplianceScheme);
        subject.Record(ObligationComparisonOutcome.Incomplete, false, ObligationSubmitterType.ComplianceScheme);

        var samples = measurements.GetMeasurementSnapshot();
        samples.Select(x => x.Value).Should().Equal(1, 1, 1);
        samples.Select(x => x.Tags[ApiMetrics.Tags.Outcome]).Should().Equal("matching", "different", "incomplete");
        samples
            .Select(x => x.Tags[ApiMetrics.Tags.EventCodes])
            .Should()
            .Equal("present", "none_retained", "none_retained");
        samples
            .Select(x => x.Tags[ApiMetrics.Tags.SubmitterType])
            .Should()
            .Equal("direct_registrant", "compliance_scheme", "compliance_scheme");
        samples.Should().OnlyContain(x => x.Tags.Count == 3);
    }
}
