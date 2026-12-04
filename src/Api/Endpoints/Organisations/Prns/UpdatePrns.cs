using Defra.WasteObligations.Api.Authentication;
using Defra.WasteObligations.Api.Dtos;
using Defra.WasteObligations.Api.Services.PrnCommonBackend;
using Defra.WasteObligations.Api.Services.WasteOrganisations;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteObligations.Api.Endpoints.Organisations.Prns;

public static class UpdatePrns
{
    public static void MapPrnsUpdate(this IEndpointRouteBuilder app)
    {
        app.MapPatch("/organisations/{organisationId:guid}/prns", Handle)
            .WithName("UpdateOrganisationPrns")
            .WithTags("PRNs")
            .WithSummary("Update the status of several PRNs")
            .WithDescription(
                "Accept or reject several PRNs by PRN ID in one request. The PRN common backend applies the batch "
                    + "atomically: if any PRN fails validation, none are updated. A PRN already in the requested "
                    + "status with an unchanged year is a no-op, subject to the expected-status check. An accepted "
                    + "PRN cannot be accepted into a different year. obligationYear may only be given when accepting; "
                    + "when it is given, every PRN must still be awaiting acceptance (409 otherwise). The common "
                    + "backend can return 422 for year validation; this API currently returns 500 for that failure."
            )
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .RequireAuthorization(PolicyNames.Write);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid organisationId,
        [FromBody] UpdatePrnsRequest request,
        [FromServices] IWasteOrganisationsService wasteOrganisationsService,
        [FromServices] IPrnCommonBackendService prnCommonBackendService,
        CancellationToken cancellationToken
    )
    {
        var organisation = await wasteOrganisationsService.Read(organisationId, cancellationToken);
        if (organisation is null)
            return Results.NotFound();

        // A year is recorded only on PRNs still awaiting acceptance. The common backend checks
        // that in the same write, so no read is needed here.
        var expectedStatus = request.ObligationYear is null ? null : PrnCommonBackendStatus.AwaitingAcceptance;

        var result = await prnCommonBackendService.UpdatePrnStatuses(
            organisationId,
            request.User.EffectiveId,
            request.GetEffectivePrnIds(),
            request.Status.ToPrnCommonBackendStatus(),
            request.ObligationYear,
            new PrnStatusUpdateOptions(expectedStatus, PrnStatusConflict.Message),
            cancellationToken
        );

        return result.ToResult();
    }
}
