using Defra.WasteObligations.Api.Data.Entities;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Defra.WasteObligations.Api.Services.ObligationCalculations;

public interface IObligationCalculationInstructionService
{
    Task<ObligationCalculationInstruction> Create(
        int obligationYear,
        Guid? submitterId,
        CancellationToken cancellationToken
    );

    Task<ObligationCalculationInstruction> Create(
        IClientSessionHandle session,
        int obligationYear,
        Guid? submitterId,
        CancellationToken cancellationToken
    );

    Task<ObligationCalculationInstruction?> Get(ObjectId id, CancellationToken cancellationToken);

    Task RecordSubmitters(
        ObjectId id,
        ObligationCalculationSubmitterCounts submitters,
        CancellationToken cancellationToken
    );
}
