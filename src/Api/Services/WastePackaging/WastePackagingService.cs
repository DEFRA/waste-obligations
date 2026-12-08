using Defra.WasteObligations.Api.Utils.Http;

namespace Defra.WasteObligations.Api.Services.WastePackaging;

public class WastePackagingService(HttpClient httpClient) : IWastePackagingService
{
    public async Task<PackagingResponse> Read(int packagingYear, CancellationToken cancellationToken)
    {
        using var request = httpClient.CreateRequest(
            HttpMethod.Get,
            $"packaging/{packagingYear}/producer-material-totals-by-submitter"
        );
        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var source = await response.Content.ReadFromJsonAsync<PackagingResponse>(cancellationToken);
        if (source?.Items is null)
            throw new InvalidOperationException("Packaging API returned an unreadable full-year response");

        // Undated source events cannot determine or explain an obligation.
        return source with
        {
            Items = source
                .Items.Select(submission =>
                    submission is null || submission.Producers is null
                        ? submission!
                        : submission with
                        {
                            Producers = submission
                                .Producers.Select(producer =>
                                    producer is null || producer.Events is null
                                        ? producer!
                                        : producer with
                                        {
                                            Events = producer.Events.Where(x => x.Date.HasValue).ToArray(),
                                        }
                                )
                                .ToArray(),
                        }
                )
                .ToArray(),
        };
    }
}
