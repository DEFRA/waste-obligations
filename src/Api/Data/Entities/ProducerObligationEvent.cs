using Defra.WasteObligations.Api.Services.WastePackaging;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Defra.WasteObligations.Api.Data.Entities;

public record ProducerObligationEvent
{
    public required int Code { get; init; }

    [BsonRepresentation(BsonType.String)]
    public required EventAction Action { get; init; }

    [BsonRepresentation(BsonType.String)]
    public required DateOnly Date { get; init; }
}
