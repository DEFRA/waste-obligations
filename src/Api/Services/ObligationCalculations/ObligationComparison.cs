using Defra.WasteObligations.Api.Consumers;
using Defra.WasteObligations.Api.Services.PrnCommonBackend;

namespace Defra.WasteObligations.Api.Services.ObligationCalculations;

public static class ObligationComparison
{
    public static IReadOnlyList<ObligationMaterialComparison> Compare(
        ObligationCalculationPayload calculation,
        IReadOnlyList<ObligationCalculationResponse> legacyCalculations
    )
    {
        var current = calculation
            .Producers.SelectMany(x => x.Materials)
            .GroupBy(x => Category(x.MaterialCode))
            .ToDictionary(x => x.Key, x => x.Sum(y => y.ObligationTonnes));
        var legacy = legacyCalculations
            .GroupBy(x => Category(x.MaterialCode))
            .ToDictionary(x => x.Key, x => x.Sum(y => (long)y.MaterialObligationValue));

        return current
            .Keys.Union(legacy.Keys)
            .OrderBy(x => x, StringComparer.Ordinal)
            .Select(x => new ObligationMaterialComparison(
                x,
                current.TryGetValue(x, out var currentValue) ? currentValue : null,
                legacy.TryGetValue(x, out var legacyValue) ? legacyValue : null
            ))
            .ToList();
    }

    private static string Category(string materialCode) =>
        materialCode == ObligationMaterials.FibreComposite ? ObligationMaterials.PaperCard : materialCode;
}
