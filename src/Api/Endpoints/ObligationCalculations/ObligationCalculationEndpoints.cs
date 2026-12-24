namespace Defra.WasteObligations.Api.Endpoints.ObligationCalculations;

public static class ObligationCalculationEndpoints
{
    public static void MapObligationCalculationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapObligationCalculationDelete();
    }
}
