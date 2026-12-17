using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Defra.WasteObligations.Api.Data;
using Defra.WasteObligations.Api.Dtos;
using Defra.WasteObligations.Api.Utils.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace Defra.WasteObligations.Api.Services.PrnCommonBackend;

public class PrnCommonBackendService(HttpClient httpClient, ILogger<PrnCommonBackendService> logger)
    : IPrnCommonBackendService,
        IBackgroundObligationCalculationSource
{
    private const string OrganisationHeaderName = "X-EPR-ORGANISATION";
    private const string UserHeaderName = "X-EPR-USER";

    public async Task<IReadOnlyList<ObligationCalculationResponse>> ReadObligationCalculations(
        Guid organisationId,
        int year,
        CancellationToken cancellationToken
    )
    {
        var request = CreateOrganisationRequest(
            HttpMethod.Get,
            $"api/v1/prn/organisation/{organisationId:D}/obligation-calculations/{year}",
            organisationId
        );
        var response = await Send(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<List<ObligationCalculationResponse>>(cancellationToken)
            ?? throw new InvalidOperationException(
                "PRN common backend returned an empty calculation records response."
            );
    }

    public async Task<IEnumerable<Obligation>> ReadObligations(
        Guid organisationId,
        int year,
        CancellationToken cancellationToken
    )
    {
        var request = CreateOrganisationRequest(
            HttpMethod.Get,
            $"api/v1/prn/obligationcalculation/{year}",
            organisationId
        );

        var response = await Send(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return [];

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.Equals(responseBody, $"Invalid year provided: {year}.", StringComparison.Ordinal))
            {
                logger.LogInformation(
                    "PRN common backend has no obligation data for organisation {OrganisationId} and unsupported obligation year {ObligationYear}",
                    organisationId,
                    year
                );

                return [];
            }
        }

        response.EnsureSuccessStatusCode();

        var obligations = await response.Content.ReadFromJsonAsync<Obligations?>(cancellationToken);

        return obligations?.ObligationData ?? [];
    }

    public async Task<PrnData?> ReadPrn(Guid organisationId, string prnId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(prnId, out var commonBackendPrnId))
            return null;

        var request = CreateOrganisationRequest(HttpMethod.Get, $"api/v1/prn/{commonBackendPrnId:D}", organisationId);

        var response = await Send(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<PrnData>(cancellationToken);
    }

    private static readonly string[] ExportFields =
    [
        "organisationId",
        "obligationYear",
        "prnNumber",
        "isExport",
        "prnStatus",
        "issuedByOrg",
        "organisationName",
        "accreditationNumber",
        "issueDate",
        "decemberWaste",
        "materialName",
        "processToBeUsed",
        "tonnageValue",
        "statusUpdatedOn",
        "lastUpdatedDate",
        "issuerNotes",
    ];

    public async IAsyncEnumerable<PrnExportRow> ExportPrns(
        Guid organisationId,
        int year,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var url = QueryHelpers.AddQueryString(
            "api/v1/prn/export",
            new Dictionary<string, string?>
            {
                ["obligationYear"] = year.ToString(CultureInfo.InvariantCulture),
                ["fields"] = string.Join(',', ExportFields),
            }
        );
        using var request = CreateOrganisationRequest(HttpMethod.Get, url, organisationId);
        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken
        );
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var rows = JsonSerializer.DeserializeAsyncEnumerable<JsonElement[]>(
            stream,
            cancellationToken: cancellationToken
        );
        await using var reader = rows.GetAsyncEnumerator(cancellationToken);
        if (
            !await reader.MoveNextAsync()
            || reader.Current is not { } header
            || !header.Select(x => x.GetString()).SequenceEqual(ExportFields)
        )
            throw new InvalidDataException("Unexpected PRN export columns.");

        while (await reader.MoveNextAsync())
        {
            if (
                reader.Current is not { } row
                || row.Length != ExportFields.Length
                || row[0].GetGuid() != organisationId
                || row[1].GetString() != year.ToString(CultureInfo.InvariantCulture)
            )
                throw new InvalidDataException("Unexpected PRN export row or scope.");

            yield return MapExportRow(row, year);
        }
    }

    private static PrnExportRow MapExportRow(JsonElement[] row, int year)
    {
        static string Required(JsonElement value) =>
            value.GetString() is { Length: > 0 } text
                ? text
                : throw new InvalidDataException("Missing PRN export value.");

        var status = Mappers.MapStatus(Required(row[4]));
        var statusDate = row[13].ValueKind == JsonValueKind.Null ? row[14] : row[13];
        var changed = status is PrnStatus.Accepted or PrnStatus.Cancelled
            ? Mappers.ToUtcDateTimeOffset(statusDate.GetDateTime())
            : (DateTimeOffset?)null;

        return new PrnExportRow(
            Required(row[2]),
            row[3].GetBoolean() ? PrnType.Pern : PrnType.Prn,
            status,
            Required(row[5]),
            Required(row[6]),
            Required(row[7]),
            Mappers.ToUtcDateTimeOffset(row[8].GetDateTime()),
            row[9].GetBoolean(),
            year,
            Mappers.MapMaterial(Required(row[10])),
            row[11].GetString(),
            row[12].GetInt32(),
            status == PrnStatus.Accepted ? changed : null,
            status == PrnStatus.Cancelled ? changed : null,
            row[15].GetString()
        );
    }

    public async Task<PrnSearchResponse> SearchPrns(
        Guid organisationId,
        PrnSearchRequest search,
        CancellationToken cancellationToken
    )
    {
        var path = QueryHelpers.AddQueryString(
            "api/v1/prn/search",
            new Dictionary<string, string?>
            {
                ["page"] = search.Page.ToString(CultureInfo.InvariantCulture),
                ["pageSize"] = search.PageSize.ToString(CultureInfo.InvariantCulture),
                ["includeTypeAhead"] = "false",
                ["search"] = search.Search,
                ["filterBy"] = search.FilterBy,
                ["sortBy"] = search.SortBy,
                ["acceptableIntoYear"] = search.AcceptableIntoYear?.ToString(CultureInfo.InvariantCulture),
                ["obligationYear"] = search.ObligationYear?.ToString(CultureInfo.InvariantCulture),
            }
        );
        var request = CreateOrganisationRequest(HttpMethod.Get, path, organisationId);

        var response = await Send(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<PrnSearchResponse>(cancellationToken);

        return result ?? throw new InvalidOperationException("PRN common backend returned an empty search response");
    }

    private HttpRequestMessage CreateOrganisationRequest(HttpMethod method, string path, Guid organisationId)
    {
        var request = httpClient.CreateRequest(method, path);
        request.Headers.Add(OrganisationHeaderName, organisationId.ToString("D"));

        return request;
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var organisationId = request.Headers.GetValues(OrganisationHeaderName).Single();

        if (request.Headers.TryGetValues(UserHeaderName, out var userHeaderValues))
        {
            var userId = userHeaderValues.Single();
            logger.LogInformation(
                "Sending PRN common backend request with X-EPR-ORGANISATION header value {OrganisationId} and X-EPR-USER header value {UserId}",
                organisationId,
                userId
            );
        }
        else
        {
            logger.LogInformation(
                "Sending PRN common backend request with X-EPR-ORGANISATION header value {OrganisationId}",
                organisationId
            );
        }

        return await httpClient.SendAsync(request, cancellationToken);
    }

    public async Task<PrnStatusUpdateResult> UpdatePrnStatus(
        Guid organisationId,
        Guid userId,
        string prnId,
        string status,
        int? obligationYear,
        CancellationToken cancellationToken
    )
    {
        if (!Guid.TryParse(prnId, out var commonBackendPrnId))
            return PrnStatusUpdateResult.NotFound;

        return await UpdatePrnStatuses(
            organisationId,
            userId,
            [commonBackendPrnId],
            status,
            obligationYear,
            options: new PrnStatusUpdateOptions(null, PrnStatusConflict.SinglePrn),
            cancellationToken
        );
    }

    // The common backend applies the batch atomically. A matching status and unchanged
    // year is a no-op, but a mismatching ExpectedStatus conflicts even for a no-op.
    // An accepted PRN cannot be accepted into another year; year validation can return
    // 422. This client currently treats that downstream response as an HTTP failure.
    public async Task<PrnStatusUpdateResult> UpdatePrnStatuses(
        Guid organisationId,
        Guid userId,
        IReadOnlyCollection<Guid> prnIds,
        string status,
        int? obligationYear,
        PrnStatusUpdateOptions options,
        CancellationToken cancellationToken
    )
    {
        var commonBackendObligationYear = obligationYear?.ToString(CultureInfo.InvariantCulture);
        var request = CreateOrganisationRequest(HttpMethod.Post, "api/v1/prn/status", organisationId);
        request.Headers.Add(UserHeaderName, userId.ToString("D"));
        request.Content = JsonContent.Create(
            prnIds.Select(x => new PrnStatusUpdate
            {
                PrnId = x,
                Status = status,
                ObligationYear = commonBackendObligationYear,
                ExpectedStatus = options.ExpectedStatus,
            })
        );

        var response = await Send(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            logger.LogWarning(
                "PRN common backend found no matching PRN for organisation {OrganisationId} in a status update of {PrnCount} PRNs: {Detail}",
                organisationId,
                prnIds.Count,
                await ReadProblemDetail(response, cancellationToken)
            );
        }

        return response.StatusCode switch
        {
            HttpStatusCode.OK => PrnStatusUpdateResult.Updated,
            HttpStatusCode.NotFound => PrnStatusUpdateResult.NotFound,
            HttpStatusCode.Conflict => throw new ConcurrencyException(options.ConflictMessage),
            _ => EnsureSuccessAndReturnUpdated(response),
        };
    }

    // The common backend's not-found detail names the missing PRN IDs, which are
    // opaque identifiers. Reading it is only for the log, so any failure to read
    // it (bad JSON, unsupported charset, a dropped connection) is logged as an
    // absent detail rather than turning the not-found result into an error.
    private static async Task<string?> ReadProblemDetail(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(cancellationToken);

            return problem?.Detail;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static PrnStatusUpdateResult EnsureSuccessAndReturnUpdated(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();

        return PrnStatusUpdateResult.Updated;
    }
}
