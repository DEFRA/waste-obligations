using System.Text.Json;
using Defra.WasteObligations.Api.Dtos;

namespace Defra.WasteObligations.Api.Services.PrnCommonBackend;

// Compile field dependencies and positional lookups once, before opening the provider stream.
public sealed class PrnExportProjection
{
    private sealed record Column(
        string? Source,
        Func<JsonElement, object?> Read,
        bool Sortable = false,
        string? Status = null
    );

    private static readonly Dictionary<string, Column> Columns = new()
    {
        ["recipient.organisationId"] = new("organisationId", x => x.GetGuid()),
        ["obligationYear"] = new("obligationYear", Year, true),
        ["number"] = new("prnNumber", Text, true),
        ["type"] = new("isExport", x => x.GetBoolean() ? PrnType.Pern : PrnType.Prn),
        ["status"] = new("prnStatus", x => Mappers.MapStatus(x.GetString())),
        ["issuer.organisationName"] = new("issuedByOrg", Text, true),
        ["recipient.displayName"] = new("organisationName", Text, true),
        ["accreditationNumber"] = new("accreditationNumber", Text, true),
        ["issuedAt"] = new("issueDate", Date, true),
        ["decemberWaste"] = new("decemberWaste", x => x.GetBoolean(), true),
        ["material"] = new("materialName", x => Mappers.MapMaterial(x.GetString())),
        ["recyclingProcess"] = new("processToBeUsed", Optional),
        ["tonnage"] = new("tonnageValue", x => x.GetInt32(), true),
        ["audit.acceptedAt"] = new("statusUpdatedOn", Date, Status: PrnStatus.Accepted),
        ["audit.cancelledAt"] = new("statusUpdatedOn", Date, Status: PrnStatus.Cancelled),
        ["audit.rejectedAt"] = new("statusUpdatedOn", Date, Status: PrnStatus.Rejected),
        ["audit.updatedAt"] = new("lastUpdatedDate", Date, true),
        ["additionalNotes"] = new("issuerNotes", Optional),
        ["id"] = new("externalId", x => x.GetGuid()),
        ["accreditationYear"] = new("accreditationYear", Year, true),
        ["reprocessingSite"] = new("reprocessingSite", Optional),
        ["reprocessorExporterAgency"] = new("reprocessorExporterAgency", Text),
        ["authorisedBy.name"] = new("prnSignatory", Optional),
        ["authorisedBy.position"] = new("prnSignatoryPosition", Optional),
        ["audit.createdAt"] = new("createdOn", Date, true),
        // The current provider only supplies a display name. Match the public read DTO.
        ["recipient.name"] = new(null, _ => null),
        ["recipient.tradingName"] = new(null, _ => null),
        ["recipient.registrationType"] = new(null, _ => null),
    };

    public static IEnumerable<string> Fields => Columns.Keys;
    public static IEnumerable<string> SortableFields => Columns.Keys.Where(name => Columns[name].Sortable);
    public string[] ProviderFields { get; }
    public string? ProviderSort { get; }
    private readonly Func<JsonElement[], object?>[] _readers;

    private PrnExportProjection(Column[] selected, string? sort)
    {
        ProviderSort = sort;
        var required = selected.Select(column => column.Source).ToHashSet();
        required.Remove("organisationId");
        required.Remove("obligationYear");
        if (selected.Any(column => column.Status != null))
            required.Add("prnStatus");

        // Stable provider order regardless of which order the caller wants.
        ProviderFields =
        [
            "organisationId",
            "obligationYear",
            .. Columns.Values.Select(column => column.Source).OfType<string>().Where(required.Contains).Distinct(),
        ];
        _readers = selected.Select(CreateReader).ToArray();
    }

    public static PrnExportProjection? Create(string[] fields, string? sort)
    {
        if (fields.Length == 0 || !fields.All(Columns.ContainsKey) || fields.Distinct().Count() != fields.Length)
            return null;

        var terms = new List<string>();
        var seen = new HashSet<string>();
        foreach (var term in sort?.Split(',') ?? [])
        {
            var start = term.IndexOf('[');
            if (start <= 0 || term[start..] is not ("[asc]" or "[desc]"))
                return null;

            var name = term[..start];
            if (!Columns.TryGetValue(name, out var column) || !column.Sortable || !seen.Add(name))
                return null;

            terms.Add(column.Source + term[start..]);
        }

        return new PrnExportProjection(
            fields.Select(field => Columns[field]).ToArray(),
            sort is null ? null : string.Join(',', terms)
        );
    }

    private Func<JsonElement[], object?> CreateReader(Column column)
    {
        if (column.Source is null)
            return _ => null;

        var index = Array.IndexOf(ProviderFields, column.Source);
        if (column.Status is null)
            return row => column.Read(row[index]);

        var status = Array.IndexOf(ProviderFields, "prnStatus");
        return row =>
            row[index].ValueKind != JsonValueKind.Null && Mappers.MapStatus(row[status].GetString()) == column.Status
                ? column.Read(row[index])
                : null;
    }

    public object?[] Read(JsonElement[] row, Guid organisationId, int year)
    {
        if (
            row.Length != ProviderFields.Length
            || row[0].GetGuid() != organisationId
            || row[1].GetString() != year.ToString(System.Globalization.CultureInfo.InvariantCulture)
        )
            throw new InvalidDataException("Unexpected PRN export row or scope.");

        return _readers.Select(read => read(row)).ToArray();
    }

    private static object Date(JsonElement value) => Mappers.ToUtcDateTimeOffset(value.GetDateTime());

    private static object Year(JsonElement value) => Mappers.ParseYear(value.GetString(), "year");

    private static string? Optional(JsonElement value) => Mappers.Optional(value.GetString());

    private static string Text(JsonElement value) =>
        value.GetString() is { Length: > 0 } text ? text : throw new InvalidDataException("Missing PRN export value.");
}
