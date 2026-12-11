using Defra.WasteObligations.Api.Data.Entities;

namespace Defra.WasteObligations.Api.Utils.Metrics;

public interface IObligationComparisonMetrics
{
    void Record(ObligationComparisonOutcome outcome, bool hasRetainedEvents, ObligationSubmitterType submitterType);

    void RecordIncompleteReason(ObligationComparisonIncompleteReason reason);
}
