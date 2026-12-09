using AwesomeAssertions;
using Defra.WasteObligations.Api.Consumers;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services.ObligationCalculations;
using Defra.WasteObligations.Api.Services.PrnCommonBackend;

namespace Defra.WasteObligations.Api.Tests.Services.ObligationCalculations;

public class ObligationComparisonTests
{
    [Fact]
    public void Compare_SumsProducersAndComparesPaperAndFibreSeparately()
    {
        var calculation = Calculation(
            [Material("PC", 2), Material("FC", 3), Material("GL", 4), Material("GR", 1)],
            [Material("PC", 7), Material("PL", 6)]
        );
        var legacy = new[] { Legacy("PC", 8), Legacy("FC", 4), Legacy("GL", 4), Legacy("GR", 1), Legacy("PL", 5) };

        var result = ObligationComparison.Compare(calculation, legacy);

        result
            .Should()
            .BeEquivalentTo(
                new ObligationMaterialComparison[]
                {
                    new ObligationMaterialComparison("PC", 9, 8),
                    new ObligationMaterialComparison("FC", 3, 4),
                    new ObligationMaterialComparison("GL", 4, 4),
                    new ObligationMaterialComparison("GR", 1, 1),
                    new ObligationMaterialComparison("PL", 6, 5),
                }
            );
    }

    [Fact]
    public void Compare_PreservesMissingValuesAndZero()
    {
        var calculation = Calculation([Material("PL", 0)]);

        var result = ObligationComparison.Compare(calculation, [Legacy("ST", 0)]);

        result
            .Should()
            .BeEquivalentTo(
                new ObligationMaterialComparison[]
                {
                    new ObligationMaterialComparison("PL", 0, null),
                    new ObligationMaterialComparison("ST", null, 0),
                }
            );
    }

    private static ObligationCalculationPayload Calculation(params MaterialObligationCalculation[][] producers) =>
        new()
        {
            Id = "65f1f6570bb08052a8a27c01",
            Version = 1,
            SchemaVersion = "v1.0",
            SubmitterOrganisationId = Guid.NewGuid(),
            SubmitterType = ObligationSubmitterType.ComplianceScheme,
            ObligationYear = 2026,
            CalculatedOn = DateTimeOffset.UnixEpoch,
            Producers = producers
                .Select(x => new ProducerObligationCalculation
                {
                    ProducerOrganisationId = Guid.NewGuid(),
                    Materials = x,
                })
                .ToList(),
        };

    private static MaterialObligationCalculation Material(string code, long tonnes) =>
        new()
        {
            MaterialCode = code,
            InputKilograms = 0,
            InputTonnes = 0,
            ObligationTonnes = tonnes,
        };

    private static ObligationCalculationResponse Legacy(string code, int tonnes) =>
        new()
        {
            SubmitterType = "ComplianceScheme",
            MaterialCode = code,
            MaterialObligationValue = tonnes,
        };
}
