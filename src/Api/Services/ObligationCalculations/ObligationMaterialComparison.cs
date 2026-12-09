namespace Defra.WasteObligations.Api.Services.ObligationCalculations;

public sealed record ObligationMaterialComparison(string MaterialCode, long? CurrentTonnes, long? LegacyTonnes);
