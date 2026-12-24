using System.ComponentModel.DataAnnotations;
using Defra.WasteObligations.Api.Authentication;
using Defra.WasteObligations.Api.Services.ObligationCalculations;
using Microsoft.AspNetCore.Mvc;
using Dtos = Defra.WasteObligations.Api.Dtos;

namespace Defra.WasteObligations.Api.Endpoints.ObligationCalculations;

public static class DeleteObligationCalculation
{
    public const string OperationId = "DeleteObligationCalculation";

    public static void MapObligationCalculationDelete(this IEndpointRouteBuilder app)
    {
        app.MapDelete("/obligation-calculations", Handle)
            .WithName(OperationId)
            .ExcludeFromDescription()
            .RequireAuthorization(PolicyNames.Write)
            .AddEndpointFilter<AllowedEndpointFilter>();
    }

    private static async Task<IResult> Handle(
        [FromQuery] Guid submitterOrganisationId,
        [FromQuery] [Range(Dtos.ObligationYear.Minimum, Dtos.ObligationYear.Maximum)] int obligationYear,
        [FromServices] IObligationCalculationService obligationCalculationService,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken
    )
    {
        var deleted = await obligationCalculationService.Delete(
            submitterOrganisationId,
            obligationYear,
            cancellationToken
        );
        if (!deleted)
            return Results.NotFound();

        loggerFactory
            .CreateLogger(typeof(DeleteObligationCalculation))
            .LogWarning(
                "Deleted obligation calculation for submitter {SubmitterId}, year {ObligationYear}",
                submitterOrganisationId,
                obligationYear
            );

        return Results.NoContent();
    }
}
