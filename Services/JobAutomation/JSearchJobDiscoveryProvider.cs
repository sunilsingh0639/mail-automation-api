using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace mail_automation.Services.JobAutomation;

public class JSearchJobDiscoveryProvider(
    IHttpClientFactory httpClientFactory,
    IConfiguration config,
    ILogger<JSearchJobDiscoveryProvider> logger) : IJobDiscoveryProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public string ProviderKey => "JSearch";

    public async Task<IReadOnlyList<DiscoveredProviderJob>> DiscoverAsync(
        JobSearchCriteria criteria,
        CancellationToken ct = default)
    {
        var apiKey = criteria.ProviderApiKey ?? config["JobProviders:JSearch:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("JSearch API key is not configured.");
        var host = string.IsNullOrWhiteSpace(criteria.ProviderHost)
            ? "jsearch.p.rapidapi.com"
            : criteria.ProviderHost.Trim();
        if (!host.Equals("jsearch.p.rapidapi.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The RapidAPI host must be jsearch.p.rapidapi.com.");

        var terms = criteria.JobTitles
            .Concat(criteria.Keywords)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (terms.Length == 0)
            throw new InvalidOperationException("Add at least one job title or keyword to your job preferences before discovering jobs.");

        var query = string.Join(" OR ", terms);
        var locations = criteria.Locations
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (locations.Length > 0)
            query += " in " + string.Join(", ", locations);

        var countryCode = criteria.CountryCode.Trim().ToLowerInvariant();
        if (!Regex.IsMatch(countryCode, "^[a-z]{2}$", RegexOptions.CultureInvariant))
            throw new InvalidOperationException("The preferred country must be a two-letter ISO country code.");

        var client = httpClientFactory.CreateClient("JSearch");
        var requestUri = $"https://{host}/search-v2" +
            $"?query={Uri.EscapeDataString(query)}" +
            $"&num_pages=1&country={Uri.EscapeDataString(countryCode)}&date_posted=all";
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Add("X-RapidAPI-Key", apiKey);
        request.Headers.Add("X-RapidAPI-Host", host);

        using var response = await client.SendAsync(request, ct);
        var responseBody = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            var requestId = TryGetRequestId(responseBody);
            var details = SanitizeErrorResponse(responseBody, apiKey) ?? "";
            var message = ApiStatusMessage(response.StatusCode, details, requestId);
            logger.LogWarning(
                "JSearch request failed with HTTP {StatusCode}. RequestId={RequestId}; Details={Details}",
                (int)response.StatusCode, requestId, details);
            throw new HttpRequestException(message, null, response.StatusCode);
        }

        JSearchResponse? payload;
        try
        {
            payload = JsonSerializer.Deserialize<JSearchResponse>(responseBody, JsonOptions);
        }
        catch (JsonException ex)
        {
            var requestId = TryGetRequestId(responseBody);
            logger.LogWarning(
                "JSearch returned invalid JSON. RequestId={RequestId}; Error={Error}",
                requestId, ex.Message);
            throw new InvalidDataException(
                $"JSearch returned invalid JSON. RequestId={requestId ?? "unavailable"}.", ex);
        }

        if (payload == null)
            throw InvalidResponse("The JSearch response root was null.", null);

        if (string.IsNullOrWhiteSpace(payload.Status))
        {
            var errorText = GetErrorText(payload.Error) ?? GetErrorText(payload.Message);
            if (!string.IsNullOrWhiteSpace(errorText))
                throw new InvalidDataException(
                    $"JSearch returned an API error. {SanitizeErrorResponse(errorText, apiKey)} RequestId={payload.RequestId ?? "unavailable"}.");
            throw InvalidResponse("The response is missing the required status property.", payload.RequestId);
        }
        if (!payload.Status.Equals("OK", StringComparison.OrdinalIgnoreCase))
        {
            var details = SanitizeErrorResponse(
                GetErrorText(payload.Error) ?? GetErrorText(payload.Message) ?? payload.Status, apiKey) ?? "";
            throw new InvalidDataException(
                $"JSearch reported API status '{payload.Status}'. {details} RequestId={payload.RequestId ?? "unavailable"}.");
        }

        if (payload.Data is not { } data || data.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            var details = GetErrorText(payload.Error) ?? GetErrorText(payload.Message);
            if (!string.IsNullOrWhiteSpace(details))
                throw new InvalidDataException(
                    $"JSearch returned an API error. {SanitizeErrorResponse(details, apiKey)} RequestId={payload.RequestId ?? "unavailable"}.");
            throw InvalidResponse("The response is missing a non-null data property.", payload.RequestId);
        }

        List<JSearchJob?>? responseJobs;
        if (data.ValueKind == JsonValueKind.Array)
        {
            responseJobs = DeserializeJobs(data, payload.RequestId);
        }
        else if (data.ValueKind == JsonValueKind.Object)
        {
            if (!data.TryGetProperty("jobs", out var jobsElement))
                throw InvalidResponse(
                    $"The data object does not contain the expected jobs property. Properties={DescribeProperties(data)}.",
                    payload.RequestId);
            if (jobsElement.ValueKind != JsonValueKind.Array)
                throw InvalidResponse(
                    $"The data.jobs property must be an array, but was {jobsElement.ValueKind}.",
                    payload.RequestId);
            JSearchData? nestedData;
            try
            {
                nestedData = JsonSerializer.Deserialize<JSearchData>(data.GetRawText(), JsonOptions);
            }
            catch (JsonException ex)
            {
                logger.LogWarning(
                    "JSearch data object could not be deserialized. RequestId={RequestId}; Properties={Properties}; Error={Error}",
                    payload.RequestId, DescribeProperties(data), ex.Message);
                throw new InvalidDataException(
                    $"JSearch data object has an invalid structure. RequestId={payload.RequestId ?? "unavailable"}.", ex);
            }
            responseJobs = nestedData?.Jobs;
            if (responseJobs == null)
                throw InvalidResponse("The data.jobs array deserialized to null.", payload.RequestId);
        }
        else
        {
            throw InvalidResponse(
                $"The data property must be an object or legacy array, but was {data.ValueKind}.",
                payload.RequestId);
        }

        if (responseJobs == null)
            throw InvalidResponse("The jobs array deserialized to null.", payload.RequestId);

        var excluded = criteria.ExcludeKeywords
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .ToArray();
        var mappedJobs = new List<DiscoveredProviderJob>();
        var invalidRecords = 0;
        foreach (var job in responseJobs)
        {
            if (job == null || string.IsNullOrWhiteSpace(job.JobTitle) ||
                string.IsNullOrWhiteSpace(job.EmployerName))
            {
                invalidRecords++;
                continue;
            }

            var searchableText = $"{job.JobTitle} {job.JobDescription}";
            if (excluded.Any(word => searchableText.Contains(word, StringComparison.OrdinalIgnoreCase)))
                continue;

            var location = FirstNonEmpty(job.JobLocation, JoinLocation(job.JobCity, job.JobState, job.JobCountry));
            mappedJobs.Add(new DiscoveredProviderJob(
                job.JobId,
                job.JobTitle,
                job.EmployerName,
                location,
                job.JobEmploymentType,
                job.JobDescription,
                NormalizeApplicationUrl(job.JobApplyLink),
                ParsePublishedDate(job),
                job.EmployerLogo,
                job.JobCity,
                job.JobCountry,
                job.JobPublisher,
                job.JobIsRemote));
        }

        if (invalidRecords > 0)
            logger.LogWarning(
                "JSearch response contained {InvalidRecordCount} job records without required title/company fields. RequestId={RequestId}",
                invalidRecords, payload.RequestId);

        return mappedJobs;
    }

    private InvalidDataException InvalidResponse(string detail, string? requestId)
    {
        logger.LogWarning(
            "JSearch response structure was invalid. RequestId={RequestId}; Detail={Detail}",
            requestId, detail);
        return new InvalidDataException(
            $"JSearch response structure was invalid. {detail} RequestId={requestId ?? "unavailable"}.");
    }

    private List<JSearchJob?>? DeserializeJobs(JsonElement jobsElement, string? requestId)
    {
        try
        {
            return JsonSerializer.Deserialize<List<JSearchJob?>>(jobsElement.GetRawText(), JsonOptions);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(
                "JSearch jobs array could not be deserialized. RequestId={RequestId}; DataType={DataType}; Error={Error}",
                requestId, jobsElement.ValueKind, ex.Message);
            throw new InvalidDataException(
                $"JSearch jobs array has an invalid structure. RequestId={requestId ?? "unavailable"}.", ex);
        }
    }

    private static string ApiStatusMessage(HttpStatusCode statusCode, string details, string? requestId)
    {
        var summary = statusCode switch
        {
            HttpStatusCode.BadRequest => "JSearch rejected the request parameters.",
            HttpStatusCode.Unauthorized => "JSearch rejected the configured API credentials.",
            HttpStatusCode.Forbidden => "JSearch denied access; verify the RapidAPI subscription and endpoint access.",
            HttpStatusCode.TooManyRequests => "JSearch rate or quota limit was reached.",
            HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable =>
                "JSearch is temporarily unavailable.",
            _ => $"JSearch returned HTTP {(int)statusCode} ({statusCode})."
        };
        var request = string.IsNullOrWhiteSpace(requestId) ? "" : $" RequestId={requestId}.";
        var responseDetails = string.IsNullOrWhiteSpace(details) ? "" : $" Provider response: {details}";
        return $"{summary}{request}{responseDetails}";
    }

    private static string? SanitizeErrorResponse(string? body, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        var safe = body.Length > 4096 ? body[..4096] : body;
        safe = safe.Replace(apiKey, "[redacted]", StringComparison.Ordinal);
        safe = Regex.Replace(
            safe,
            "(?i)(api[_ -]?key|authorization|access[_ -]?token|secret)(\\s*[:=]\\s*)(\"?)[^\"\\s,}]+",
            "$1$2[redacted]");
        safe = new string(safe.Where(c => !char.IsControl(c) || c is '\r' or '\n' or '\t').ToArray()).Trim();
        return safe.Length > 800 ? safe[..800] : safe;
    }

    private static string? TryGetRequestId(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("request_id", out var id) &&
                   id.ValueKind == JsonValueKind.String
                ? id.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string DescribeProperties(JsonElement element) =>
        string.Join(", ", element.EnumerateObject()
            .Select(property => $"{property.Name}:{property.Value.ValueKind}"));

    private static string? GetErrorText(JsonElement? element)
    {
        if (element is not { } value || value.ValueKind is JsonValueKind.Null or JsonValueKind.False)
            return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

    private static string? JoinLocation(params string?[] values)
    {
        var parts = values.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        return parts.Length == 0 ? null : string.Join(", ", parts);
    }

    private static string? NormalizeApplicationUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? new UriBuilder(uri) { Fragment = "" }.Uri.AbsoluteUri
            : null;

    private static DateTime? ParsePublishedDate(JSearchJob job)
    {
        if (DateTime.TryParse(job.JobPostedAtDatetimeUtc, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
            return date;
        if (job.JobPostedAtTimestamp is long timestamp)
        {
            try { return DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime; }
            catch (ArgumentOutOfRangeException) { }
        }
        return null;
    }

    private sealed class JSearchResponse
    {
        [JsonPropertyName("status")]
        public string? Status { get; set; }
        [JsonPropertyName("request_id")]
        public string? RequestId { get; set; }
        [JsonPropertyName("parameters")]
        public JsonElement? Parameters { get; set; }
        [JsonPropertyName("data")]
        public JsonElement? Data { get; set; }
        [JsonPropertyName("error")]
        public JsonElement? Error { get; set; }
        [JsonPropertyName("message")]
        public JsonElement? Message { get; set; }
    }

    private sealed class JSearchData
    {
        [JsonPropertyName("jobs")]
        public List<JSearchJob?>? Jobs { get; set; }
        [JsonPropertyName("cursor")]
        public string? Cursor { get; set; }
    }

    private sealed class JSearchJob
    {
        [JsonPropertyName("job_id")]
        public string? JobId { get; set; }
        [JsonPropertyName("job_title")]
        public string? JobTitle { get; set; }
        [JsonPropertyName("employer_name")]
        public string? EmployerName { get; set; }
        [JsonPropertyName("employer_logo")]
        public string? EmployerLogo { get; set; }
        [JsonPropertyName("job_publisher")]
        public string? JobPublisher { get; set; }
        [JsonPropertyName("job_employment_type")]
        public string? JobEmploymentType { get; set; }
        [JsonPropertyName("job_description")]
        public string? JobDescription { get; set; }
        [JsonPropertyName("job_apply_link")]
        public string? JobApplyLink { get; set; }
        [JsonPropertyName("job_is_remote")]
        public bool? JobIsRemote { get; set; }
        [JsonPropertyName("job_posted_at_datetime_utc")]
        public string? JobPostedAtDatetimeUtc { get; set; }
        [JsonPropertyName("job_posted_at_timestamp")]
        public long? JobPostedAtTimestamp { get; set; }
        [JsonPropertyName("job_location")]
        public string? JobLocation { get; set; }
        [JsonPropertyName("job_city")]
        public string? JobCity { get; set; }
        [JsonPropertyName("job_state")]
        public string? JobState { get; set; }
        [JsonPropertyName("job_country")]
        public string? JobCountry { get; set; }
    }
}
