using System.Diagnostics.Metrics;
using Amazon.CloudWatch.EMF.Model;
using Defra.WasteObligations.Api.Data.Entities;

namespace Defra.WasteObligations.Api.Utils.Metrics;

public sealed class ObligationComparisonMetrics(IMeterFactory factory) : IObligationComparisonMetrics
{
    private readonly Counter<long> _comparisons = factory
        .Create(Metrics.MeterName)
        .CreateCounter<long>(Metrics.Names.ObligationCalculationComparisonOutcome, nameof(Unit.COUNT));
    private readonly Counter<long> _incompleteReasons = factory
        .Create(Metrics.MeterName)
        .CreateCounter<long>(Metrics.Names.ObligationCalculationComparisonIncompleteReason, nameof(Unit.COUNT));

    public void RecordIncompleteReason(ObligationComparisonIncompleteReason reason) =>
        _incompleteReasons.Add(
            1,
            new KeyValuePair<string, object?>(
                Metrics.Tags.Outcome,
                reason switch
                {
                    ObligationComparisonIncompleteReason.MissingMaterialData => "missing_material_data",
                    ObligationComparisonIncompleteReason.ProcessingFailure => "processing_failure",
                    _ => throw new ArgumentOutOfRangeException(nameof(reason)),
                }
            )
        );

    public void Record(
        ObligationComparisonOutcome outcome,
        bool hasRetainedEvents,
        ObligationSubmitterType submitterType
    )
    {
        _comparisons.Add(
            1,
            new KeyValuePair<string, object?>(
                Metrics.Tags.Outcome,
                outcome switch
                {
                    ObligationComparisonOutcome.Matching => "matching",
                    ObligationComparisonOutcome.Different => "different",
                    ObligationComparisonOutcome.Incomplete => "incomplete",
                    _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
                }
            ),
            new KeyValuePair<string, object?>(
                Metrics.Tags.EventCodes,
                hasRetainedEvents switch
                {
                    true => "present",
                    false => "none_retained",
                }
            ),
            new KeyValuePair<string, object?>(
                Metrics.Tags.SubmitterType,
                submitterType switch
                {
                    ObligationSubmitterType.DirectRegistrant => "direct_registrant",
                    ObligationSubmitterType.ComplianceScheme => "compliance_scheme",
                    _ => "unknown",
                }
            )
        );
    }
}
