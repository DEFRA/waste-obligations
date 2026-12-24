using Defra.WasteObligations.Api.Data.Entities;

namespace Defra.WasteObligations.Api.Services.ObligationCalculations;

public interface IObligationCalculationService
{
    /// <summary>
    /// Saves calculation data using the current version read during this save attempt.
    /// The incoming ID and version are ignored; they do not enforce caller-side concurrency.
    /// A conflict must be retried by the caller with a fresh save attempt.
    /// </summary>
    Task<CalculationSaveResult> SaveWithOutcome(ObligationCalculation calculation, CancellationToken cancellationToken);

    Task<ObligationCalculation> Save(ObligationCalculation calculation, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the current calculation and its archived versions for one submitter and year, in one transaction.
    /// For non-production use only: no audit or analytics event is recorded.
    /// Returns false when there is no calculation to remove.
    /// </summary>
    Task<bool> Delete(Guid submitterOrganisationId, int obligationYear, CancellationToken cancellationToken);
}
