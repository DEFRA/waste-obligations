namespace Defra.WasteObligations.Api.Services.PrnCommonBackend;

public sealed record PrnExportRow(
    string Number,
    string Type,
    string Status,
    string IssuedBy,
    string IssuedTo,
    string AccreditationNumber,
    DateTimeOffset IssuedAt,
    bool DecemberWaste,
    int ObligationYear,
    string Material,
    string? RecyclingProcess,
    int Tonnage,
    DateTimeOffset? AcceptedAt,
    DateTimeOffset? CancelledAt,
    string? IssuerNote
);
