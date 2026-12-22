using System.Diagnostics;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Defra.WasteObligations.Api.Data.Entities;

[BsonIgnoreExtraElements]
public record ObligationCalculationInstruction
{
    public const string CollectionName = "_obligation_calculation_instructions";

    public ObjectId Id { get; init; } = ObjectId.GenerateNewId();

    public required int ObligationYear { get; init; }

    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid? SubmitterId { get; init; }

    public string CorrelationId { get; init; } = ActivityTraceId.CreateRandom().ToString();

    [BsonRepresentation(BsonType.String)]
    public ObligationCalculationInstructionStatus Status { get; init; } =
        ObligationCalculationInstructionStatus.Pending;

    public int FailureCount { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime CreatedAt { get; init; }

    /// <summary>When the latest attempt started.</summary>
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? StartedAt { get; init; }

    /// <summary>When the instruction completed, or failed for the last time.</summary>
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? CompletedAt { get; init; }

    /// <summary>The latest attempt's submitters by outcome, once it has been through the packaging data.</summary>
    public ObligationCalculationSubmitterCounts? Submitters { get; init; }
}

public record ObligationCalculationSubmitterCounts
{
    public int Created { get; init; }
    public int Updated { get; init; }
    public int Unchanged { get; init; }
    public int Failed { get; init; }
}
