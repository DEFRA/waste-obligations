using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Defra.WasteObligations.Api.Dtos.Attributes;
using Defra.WasteObligations.Api.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteObligations.Api.Dtos;

public record SearchOrganisationPrnsRequest : IValidatableObject
{
    [Description("Searches PRN number or issuer organisation name")]
    [FromQuery(Name = "search")]
    public string? Search { get; init; }

    [Description("PRN status")]
    [FromQuery(Name = "status")]
    [EnumValue<OrganisationPrnStatus>(ErrorMessage = "Invalid PRN status")]
    public string? Status { get; init; }

    [Description("PRN list sort order")]
    [FromQuery(Name = "sort")]
    [EnumValue<OrganisationPrnSort>(ErrorMessage = "Invalid PRN sort")]
    public string? Sort { get; init; }

    [Description("PRN material. Only supported together with status=AwaitingAcceptance")]
    [FromQuery(Name = "material")]
    [EnumValue<OrganisationPrnMaterial>(ErrorMessage = "Invalid PRN material")]
    public string? Material { get; init; }

    [Description(
        "Only PRNs that can be accepted into this year at the current date. Only supported together with status=AwaitingAcceptance"
    )]
    [FromQuery(Name = "acceptableIntoYear")]
    [Range(
        global::Defra.WasteObligations.Api.Dtos.ObligationYear.Minimum,
        global::Defra.WasteObligations.Api.Dtos.ObligationYear.Maximum
    )]
    public int? AcceptableIntoYear { get; init; }

    [Description("Only PRNs assigned to this obligation year, in any status")]
    [FromQuery(Name = "obligationYear")]
    [Range(
        global::Defra.WasteObligations.Api.Dtos.ObligationYear.Minimum,
        global::Defra.WasteObligations.Api.Dtos.ObligationYear.Maximum
    )]
    public int? ObligationYear { get; init; }

    [Description("Page number (1-based), defaults to 1 if not specified")]
    [FromQuery(Name = "page")]
    [Minimum(1)]
    public int? Page { get; init; }

    [Description("Items per page. Defaults to 20. Maximum 100, or 500 with obligationYear.")]
    [FromQuery(Name = "pageSize")]
    [Range(1, 500)]
    public int? PageSize { get; init; }

    public int EffectivePage => Page ?? 1;
    public int EffectivePageSize => PageSize ?? 20;

    public OrganisationPrnStatus? ParsedStatus() => Status?.FromJsonValue<OrganisationPrnStatus>();

    public OrganisationPrnSort? ParsedSort() => Sort?.FromJsonValue<OrganisationPrnSort>();

    public OrganisationPrnMaterial? ParsedMaterial() => Material?.FromJsonValue<OrganisationPrnMaterial>();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (PageSize > 100 && ObligationYear is null)
        {
            yield return new ValidationResult("Page sizes above 100 require obligationYear", [nameof(PageSize)]);
        }

        if (Material is not null && ParsedStatus() != OrganisationPrnStatus.AwaitingAcceptance)
        {
            yield return new ValidationResult(
                "material filtering is only supported together with status=AwaitingAcceptance",
                [nameof(Material)]
            );
        }

        if (AcceptableIntoYear is not null && ParsedStatus() != OrganisationPrnStatus.AwaitingAcceptance)
        {
            yield return new ValidationResult(
                "acceptableIntoYear filtering is only supported together with status=AwaitingAcceptance",
                [nameof(AcceptableIntoYear)]
            );
        }
    }
}
