using System.Text.Json;
using Defra.WasteObligations.Api.Authentication;
using Defra.WasteObligations.Api.Dtos;
using Defra.WasteObligations.Api.Services.PrnCommonBackend;
using Defra.WasteObligations.Api.Services.WasteOrganisations;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteObligations.Api.Endpoints.Organisations.Prns;

public static class ExportPrns
{
    private const string ContentType = "application/x-ndjson";

    public static void MapPrnsExport(this IEndpointRouteBuilder app)
    {
        app.MapGet("/organisations/{organisationId:guid}/prns/export", Handle)
            .WithName("ExportOrganisationPrns")
            .WithTags("PRNs")
            .WithSummary("Stream PRNs assigned to an obligation year")
            .WithDescription(
                "Supply unique comma-separated fields in output order: "
                    + string.Join(", ", PrnExportProjection.Fields)
                    + ". Optional sort uses field[asc],field[desc]. Sortable fields: "
                    + string.Join(", ", PrnExportProjection.SortableFields)
                    + ". Default: issuedAt[desc],number[asc]. NDJSON contains a header array, one array per note and a final count object."
            )
            .Produces<string>(StatusCodes.Status200OK, ContentType)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .RequireAuthorization(PolicyNames.Read);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid organisationId,
        [FromQuery] int obligationYear,
        [FromQuery] string fields,
        [FromQuery] string? sort,
        [FromServices] IWasteOrganisationsService organisations,
        [FromServices] IPrnCommonBackendService source,
        CancellationToken cancellationToken
    )
    {
        var names = fields.Split(',');
        var projection = PrnExportProjection.Create(names, sort);
        if (obligationYear is < ObligationYear.Minimum or > ObligationYear.Maximum || projection is null)
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid obligation year, export fields or sort"
            );

        if (await organisations.Read(organisationId, cancellationToken) is null)
            return Results.NotFound();

        return Results.Stream(
            async stream =>
            {
                await using var writer = new StreamWriter(
                    stream,
                    new System.Text.UTF8Encoding(false),
                    16384,
                    leaveOpen: true
                );
                var count = 0;
                await writer.WriteLineAsync(JsonSerializer.Serialize(names));
                await foreach (
                    var note in source.ExportPrns(organisationId, obligationYear, projection, cancellationToken)
                )
                {
                    await writer.WriteLineAsync(JsonSerializer.Serialize(note));
                    count++;
                }
                await writer.WriteLineAsync(JsonSerializer.Serialize(new { count }));
                await writer.FlushAsync(cancellationToken);
            },
            ContentType
        );
    }
}
