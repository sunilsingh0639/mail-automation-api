using System.Globalization;
using System.Text.Json;

namespace mail_automation.Services.JobAutomation;

public class LeverJobDiscoveryProvider(
    IHttpClientFactory httpClientFactory,
    ILogger<LeverJobDiscoveryProvider> logger) : IJobDiscoveryProvider
{
    public string ProviderKey => "Lever";

    public async Task<IReadOnlyList<DiscoveredProviderJob>> DiscoverAsync(
        JobSearchCriteria criteria,
        CancellationToken ct = default)
    {
        var boards = criteria.BoardIdentifiers ?? [];
        if (boards.Count == 0)
            throw new InvalidOperationException("Configure at least one Lever company/site identifier.");

        var client = httpClientFactory.CreateClient("Lever");
        var jobs = new List<DiscoveredProviderJob>();
        foreach (var board in boards.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsSafeBoardIdentifier(board))
                throw new InvalidOperationException($"Invalid Lever board identifier '{board}'.");

            using var response = await client.GetAsync(
                $"https://api.lever.co/v0/postings/{Uri.EscapeDataString(board)}?mode=json",
                ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Lever board {Board} returned HTTP {StatusCode}.", board,
                    (int)response.StatusCode);
                throw new HttpRequestException(
                    $"Lever board '{board}' returned HTTP {(int)response.StatusCode}.",
                    null, response.StatusCode);
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException($"Lever board '{board}' returned an unexpected postings structure.");

                foreach (var element in document.RootElement.EnumerateArray())
                {
                    var title = GetString(element, "text");
                    var url = GetString(element, "hostedUrl");
                    if (string.IsNullOrWhiteSpace(title))
                        continue;

                    string? location = null;
                    string? commitment = null;
                    if (element.TryGetProperty("categories", out var categories))
                    {
                        location = GetString(categories, "location");
                        commitment = GetString(categories, "commitment");
                    }
                    var description = GetString(element, "descriptionPlain");
                    var created = ParseMilliseconds(GetString(element, "createdAt"));
                    jobs.Add(new DiscoveredProviderJob(
                        GetString(element, "id"),
                        title,
                        board,
                        location,
                        commitment,
                        description,
                        url,
                        created,
                        Publisher: "Lever"));
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Lever board '{board}' returned invalid JSON.", ex);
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

    private static DateTime? ParseMilliseconds(string? value)
    {
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds))
            return null;
        try { return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime; }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
