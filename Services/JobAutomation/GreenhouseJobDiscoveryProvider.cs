using System.Globalization;
using System.Text.Json;

namespace mail_automation.Services.JobAutomation;

public class GreenhouseJobDiscoveryProvider(
    IHttpClientFactory httpClientFactory,
    ILogger<GreenhouseJobDiscoveryProvider> logger) : IJobDiscoveryProvider
{
    public string ProviderKey => "Greenhouse";

    public async Task<IReadOnlyList<DiscoveredProviderJob>> DiscoverAsync(
        JobSearchCriteria criteria,
        CancellationToken ct = default)
    {
        var boards = criteria.BoardIdentifiers ?? [];
        if (boards.Count == 0)
            throw new InvalidOperationException("Configure at least one Greenhouse board identifier.");

        var client = httpClientFactory.CreateClient("Greenhouse");
        var jobs = new List<DiscoveredProviderJob>();
        foreach (var board in boards.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsSafeBoardIdentifier(board))
                throw new InvalidOperationException($"Invalid Greenhouse board identifier '{board}'.");

            using var response = await client.GetAsync(
                $"https://boards-api.greenhouse.io/v1/boards/{Uri.EscapeDataString(board)}/jobs?content=true",
                ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Greenhouse board {Board} returned HTTP {StatusCode}.", board,
                    (int)response.StatusCode);
                throw new HttpRequestException(
                    $"Greenhouse board '{board}' returned HTTP {(int)response.StatusCode}.",
                    null, response.StatusCode);
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                if (!document.RootElement.TryGetProperty("jobs", out var elements) ||
                    elements.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException($"Greenhouse board '{board}' returned an unexpected jobs structure.");

                foreach (var element in elements.EnumerateArray())
                {
                    var title = GetString(element, "title");
                    var url = GetString(element, "absolute_url");
                    if (string.IsNullOrWhiteSpace(title))
                        continue;

                    var location = element.TryGetProperty("location", out var locationElement)
                        ? GetString(locationElement, "name")
                        : null;
                    var description = GetString(element, "content");
                    var published = ParseDate(GetString(element, "updated_at"));
                    jobs.Add(new DiscoveredProviderJob(
                        element.TryGetProperty("id", out var id) ? id.ToString() : null,
                        title,
                        board,
                        location,
                        null,
                        description,
                        url,
                        published,
                        Publisher: "Greenhouse"));
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Greenhouse board '{board}' returned invalid JSON.", ex);
            }
        }
        return jobs;
    }

    private static bool IsSafeBoardIdentifier(string value) =>
        value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_');

    private static string? GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static DateTime? ParseDate(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : null;
}
