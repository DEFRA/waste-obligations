using Defra.WasteObligations.Api.Endpoints.Admin;
using Defra.WasteObligations.Api.Endpoints.ComplianceDeclarations;
using Defra.WasteObligations.Api.Endpoints.ObligationCalculations;
using Defra.WasteObligations.Api.Endpoints.Organisations;

namespace Defra.WasteObligations.Api.Endpoints;

public static class Endpoints
{
    public static void MapApiEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapAdminEndpoints();
        app.MapOrganisationEndpoints();
        app.MapComplianceDeclarationEndpoints();
        app.MapObligationCalculationEndpoints();
    }
}
