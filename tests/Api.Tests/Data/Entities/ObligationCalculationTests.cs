using AutoFixture;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services.WastePackaging;
using Defra.WasteObligations.Testing.Fixtures.Entities;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace Defra.WasteObligations.Api.Tests.Data.Entities;

public class ObligationCalculationTests
{
    [Fact]
    public void RequiresNewVersion_WhenDataIsEquivalentAndReordered_ShouldBeFalse()
    {
        var current = ObligationCalculationFixture.Default().Create();
        var incoming = current with
        {
            Producers = current
                .Producers.Reverse()
                .Select(x => x with { Materials = x.Materials.Reverse().Select(x => x with { }).ToArray() })
                .ToArray(),
        };

        incoming.RequiresNewVersion(current).Should().BeFalse();
    }

    [Theory]
    [InlineData("calculatedOn")]
    [InlineData("id")]
    [InlineData("version")]
    [InlineData("schemaVersion")]
    public void RequiresNewVersion_WhenOnlyIgnoredFieldsChange_ShouldBeFalse(string change)
    {
        var current = ObligationCalculationFixture.Default().Create();
        var incoming = change switch
        {
            "calculatedOn" => current with { CalculatedOn = current.CalculatedOn.AddDays(1) },
            "id" => current with { Id = ObjectId.GenerateNewId() },
            "version" => current with { Version = current.Version + 1 },
            _ => WithOlderSchemaVersion(current),
        };

        incoming.RequiresNewVersion(current).Should().BeFalse();
    }

    [Theory]
    [InlineData("submitterType")]
    [InlineData("producerId")]
    [InlineData("producerRemoved")]
    [InlineData("producerAdded")]
    [InlineData("materialCode")]
    [InlineData("materialRemoved")]
    [InlineData("materialAdded")]
    [InlineData("inputKilograms")]
    [InlineData("inputTonnes")]
    [InlineData("obligationTonnes")]
    public void RequiresNewVersion_WhenCalculationDataChanges_ShouldBeTrue(string change)
    {
        var current = ObligationCalculationFixture.Default().Create();
        var producer = current.Producers[0];
        var material = producer.Materials[0];
        var incoming = change switch
        {
            "submitterType" => current with { SubmitterType = ObligationSubmitterType.ComplianceScheme },
            "producerId" => current with
            {
                Producers = [producer with { ProducerOrganisationId = Guid.NewGuid() }, current.Producers[1]],
            },
            "producerRemoved" => current with { Producers = [producer] },
            "producerAdded" => current with
            {
                Producers = [.. current.Producers, producer with { ProducerOrganisationId = Guid.NewGuid() }],
            },
            "materialRemoved" => current with
            {
                Producers = [producer with { Materials = [material] }, current.Producers[1]],
            },
            "materialAdded" => current with
            {
                Producers =
                [
                    producer with
                    {
                        Materials = [.. producer.Materials, material with { MaterialCode = "PC" }],
                    },
                    current.Producers[1],
                ],
            },
            _ => current with
            {
                Producers =
                [
                    producer with
                    {
                        Materials =
                        [
                            change switch
                            {
                                "materialCode" => material with { MaterialCode = "PC" },
                                "inputKilograms" => material with { InputKilograms = 50_400 },
                                "inputTonnes" => material with { InputTonnes = 51 },
                                _ => material with { ObligationTonnes = 29 },
                            },
                            .. producer.Materials.Skip(1),
                        ],
                    },
                    current.Producers[1],
                ],
            },
        };

        incoming.RequiresNewVersion(current).Should().BeTrue();
    }

    [Theory]
    [InlineData("days")]
    [InlineData("added")]
    [InlineData("removed")]
    [InlineData("code")]
    [InlineData("action")]
    [InlineData("date")]
    [InlineData("duplicate")]
    public void RequiresNewVersion_WhenRetainedInputsChangeWithSameTonnes_ShouldBeTrue(string change)
    {
        var current = ObligationCalculationFixture.Default().Create();
        var retained = new ProducerObligationEvent
        {
            Code = 2,
            Action = EventAction.Left,
            Date = new DateOnly(2025, 7, 1),
        };
        var producer = current.Producers[0] with { DaysObligated = 365, Events = [retained] };
        current = current with { Producers = [producer, .. current.Producers.Skip(1)] };
        var changed = change switch
        {
            "days" => producer with { DaysObligated = 364 },
            "added" => producer with { Events = [retained, retained with { Code = 3 }] },
            "removed" => producer with { Events = [] },
            "code" => producer with { Events = [retained with { Code = 3 }] },
            "action" => producer with { Events = [retained with { Action = EventAction.Joined }] },
            "date" => producer with { Events = [retained with { Date = retained.Date.AddDays(1) }] },
            _ => producer with { Events = [retained, retained] },
        };
        var incoming = current with { Producers = [changed, .. current.Producers.Skip(1)] };

        incoming.RequiresNewVersion(current).Should().BeTrue();
    }

    [Fact]
    public void RequiresNewVersion_WhenRetainedEventMultisetIsReordered_ShouldBeFalse()
    {
        var current = ObligationCalculationFixture.Default().Create();
        var retained = new ProducerObligationEvent
        {
            Code = 2,
            Action = EventAction.Left,
            Date = new DateOnly(2025, 7, 1),
        };
        var producer = current.Producers[0] with { Events = [retained, retained, retained with { Code = 3 }] };
        current = current with { Producers = [producer, .. current.Producers.Skip(1)] };
        var incoming = current with
        {
            Producers = [producer with { Events = producer.Events.Reverse().ToArray() }, .. current.Producers.Skip(1)],
        };

        incoming.RequiresNewVersion(current).Should().BeFalse();
    }

    private static ObligationCalculation WithOlderSchemaVersion(ObligationCalculation calculation)
    {
        var document = calculation.ToBsonDocument();
        document["schemaVersion"] = "v0.9";

        return BsonSerializer.Deserialize<ObligationCalculation>(document);
    }
}
