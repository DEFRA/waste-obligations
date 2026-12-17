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
    private static readonly Dictionary<string, Func<PrnExportRow, object?>> Columns = new()
    {
        ["number"] = row => row.Number,
        ["type"] = row => row.Type,
        ["status"] = row => row.Status,
        ["issuedBy"] = row => row.IssuedBy,
        ["issuedTo"] = row => row.IssuedTo,
        ["accreditationNumber"] = row => row.AccreditationNumber,
        ["issuedAt"] = row => row.IssuedAt,
        ["decemberWaste"] = row => row.DecemberWaste,
        ["obligationYear"] = row => row.ObligationYear,
        ["material"] = row => row.Material,
        ["recyclingProcess"] = row => row.RecyclingProcess,
        ["tonnage"] = row => row.Tonnage,
        ["acceptedAt"] = row => row.AcceptedAt,
        ["cancelledAt"] = row => row.CancelledAt,
        ["issuerNote"] = row => row.IssuerNote,
    };

    public static void MapPrnsExport(this IEndpointRouteBuilder app)
    {
        app.MapGet("/organisations/{organisationId:guid}/prns/export", Handle)
            .WithName("ExportOrganisationPrns")
            .WithTags("PRNs")
            .WithSummary("Stream PRNs assigned to an obligation year")
            .WithDescription(
                "Supply unique comma-separated fields in output order: "
                    + string.Join(", ", Columns.Keys)
                    + ". NDJSON contains a header array, one array per note and a final count object."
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
        [FromServices] IWasteOrganisationsService organisations,
        [FromServices] IPrnCommonBackendService source,
        CancellationToken cancellationToken
    )
    {
        var names = fields.Split(',');
        if (
            obligationYear is < ObligationYear.Minimum or > ObligationYear.Maximum
            || names.Any(name => !Columns.ContainsKey(name))
            || names.Distinct().Count() != names.Length
        )
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid obligation year or export fields"
            );

        if (await organisations.Read(organisationId, cancellationToken) is null)
            return Results.NotFound();

        var selectors = names.Select(name => Columns[name]).ToArray();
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
                await foreach (var note in source.ExportPrns(organisationId, obligationYear, cancellationToken))
                {
                    await writer.WriteLineAsync(JsonSerializer.Serialize(selectors.Select(select => select(note))));
                    count++;
                }
                await writer.WriteLineAsync(JsonSerializer.Serialize(new { count }));
                await writer.FlushAsync(cancellationToken);
            },
            ContentType
        );
    }
}
