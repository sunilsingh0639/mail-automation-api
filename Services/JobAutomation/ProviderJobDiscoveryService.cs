using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using mail_automation.Data;
using mail_automation.Entities.JobAutomation;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Services.JobAutomation;

public record ProviderDiscoveryResult(
    bool Success,
    int JobsAdded,
    int DuplicatesSkipped,
    string? ErrorMessage = null,
    int? HttpStatusCode = null,
    int TotalJobsFetched = 0,
    int MatchedJobs = 0,
    int ExistingJobsMatched = 0,
    int UnmatchedJobs = 0,
    int InvalidRecords = 0,
    int InBatchDuplicates = 0,
    int CrossProviderDuplicates = 0,
    int CurrentUserDatabaseDuplicates = 0,
    List<ProviderDiscoveryStatus>? Providers = null);

public record ProviderDiscoveryStatus(
    string Provider,
    string Status,
    int JobsFetched,
    bool JobDiscoveryEnabled,
    string? Message = null);

public interface IProviderJobDiscoveryService
{
    Task<ProviderDiscoveryResult> ValidateAndDiscoverAsync(
        int userId, string providerKey, CancellationToken ct = default);
    Task<ProviderDiscoveryResult> DiscoverConnectedAsync(
        int userId, CancellationToken ct = default);
}

public class ProviderJobDiscoveryService(
    CareerMailerDbContext db,
    IEnumerable<IJobDiscoveryProvider> providers,
    IJobMatchingService matchingService,
    IDataProtectionProvider dataProtectionProvider,
    ILogger<ProviderJobDiscoveryService> logger) : IProviderJobDiscoveryService
{
    private const string JSearchProtectorPurpose = "CareerMailer.JobProviders.JSearch.v1";

    public async Task<ProviderDiscoveryResult> ValidateAndDiscoverAsync(
        int userId,
        string providerKey,
        CancellationToken ct = default)
    {
        var provider = providers.FirstOrDefault(x =>
            x.ProviderKey.Equals(providerKey, StringComparison.OrdinalIgnoreCase));
        if (provider == null)
            return new(false, 0, 0, $"Provider '{providerKey}' is not configured.", 503);
        return await DiscoverProviderAsync(userId, provider, validateConnection: true,
            Guid.NewGuid(), ct);
    }

    public async Task<ProviderDiscoveryResult> DiscoverConnectedAsync(
        int userId,
        CancellationToken ct = default)
    {
        var executionId = Guid.NewGuid();
        var totalAdded = 0;
        var totalDuplicates = 0;
        var totalFetched = 0;
        var totalMatched = 0;
        var totalExistingMatched = 0;
        var totalUnmatched = 0;
        var totalInvalid = 0;
        var totalInBatchDuplicates = 0;
        var totalCrossProviderDuplicates = 0;
        var totalCurrentUserDatabaseDuplicates = 0;
        var errors = new List<string>();
        var providerStatuses = new List<ProviderDiscoveryStatus>();
        var connections = await db.JobSourceConnections
            .Where(x => x.UserId == userId && x.IsEnabled && x.Status == "Connected")
            .ToListAsync(ct);

        foreach (var connection in connections)
        {
            var provider = providers.FirstOrDefault(x =>
                x.ProviderKey.Equals(connection.ProviderKey, StringComparison.OrdinalIgnoreCase));
            if (provider == null)
            {
                if (connection.ProviderKey.Equals("LinkedIn", StringComparison.OrdinalIgnoreCase))
                {
                    providerStatuses.Add(new("LinkedIn", "ProfileAuthorized", 0, false,
                        "Profile authorization does not provide an official job discovery API."));
                }
                else
                {
                    providerStatuses.Add(new(connection.ProviderKey, "Skipped", 0, false,
                        "No authorized official job discovery integration is configured."));
                }
                continue;
            }

            var result = await DiscoverProviderAsync(userId, provider,
                validateConnection: false, executionId, ct);
            totalAdded += result.JobsAdded;
            totalDuplicates += result.DuplicatesSkipped;
            totalFetched += result.TotalJobsFetched;
            totalMatched += result.MatchedJobs;
            totalExistingMatched += result.ExistingJobsMatched;
            totalUnmatched += result.UnmatchedJobs;
            totalInvalid += result.InvalidRecords;
            totalInBatchDuplicates += result.InBatchDuplicates;
            totalCrossProviderDuplicates += result.CrossProviderDuplicates;
            totalCurrentUserDatabaseDuplicates += result.CurrentUserDatabaseDuplicates;
            providerStatuses.Add(new(provider.ProviderKey,
                result.Success ? "Success" : "Failed",
                result.TotalJobsFetched,
                true,
                result.ErrorMessage));
            if (!result.Success && result.ErrorMessage != null)
                errors.Add($"{provider.ProviderKey}: {result.ErrorMessage}");
        }

        return new(errors.Count == 0, totalAdded, totalDuplicates,
            errors.Count == 0 ? null : string.Join("; ", errors),
            null, totalFetched, totalMatched, totalExistingMatched, totalUnmatched,
            totalInvalid, totalInBatchDuplicates, totalCrossProviderDuplicates,
            totalCurrentUserDatabaseDuplicates,
            providerStatuses);
    }

    private async Task<ProviderDiscoveryResult> DiscoverProviderAsync(
        int userId,
        IJobDiscoveryProvider provider,
        bool validateConnection,
        Guid executionId,
        CancellationToken ct)
    {
        var connection = await db.JobSourceConnections.FirstOrDefaultAsync(
            x => x.UserId == userId && x.ProviderKey == provider.ProviderKey, ct);
        if (!validateConnection && (connection == null || connection.Status != "Connected" || !connection.IsEnabled))
            return new(true, 0, 0);

        var sync = new ProviderSyncLog
        {
            UserId = userId,
            ProviderKey = provider.ProviderKey,
            Status = "Running"
        };
        db.ProviderSyncLogs.Add(sync);
        await db.SaveChangesAsync(ct);

        try
        {
            var preference = await db.JobPreferences.FirstOrDefaultAsync(x => x.UserId == userId, ct);
            if (preference == null)
                throw new InvalidOperationException("Save job preferences before discovering jobs.");

            var (jsearchApiKey, jsearchHost) = provider.ProviderKey.Equals("JSearch", StringComparison.OrdinalIgnoreCase)
                ? DecryptJSearchConfiguration(connection?.EncryptedConfiguration)
                : (null, null);
            var criteria = new JobSearchCriteria(
                Deserialize(preference.JobTitles),
                Deserialize(preference.Keywords),
                Deserialize(preference.Locations),
                Deserialize(preference.ExcludeKeywords),
                Deserialize(preference.JobTypes),
                preference.MinExperienceYears,
                preference.MaxExperienceYears,
                preference.CountryCode,
                ParseBoardIdentifiers(connection?.AccountLabel),
                jsearchApiKey,
                jsearchHost);
            var existingBefore = await db.DiscoveredJobs.CountAsync(x => x.UserId == userId, ct);
            var jobs = await provider.DiscoverAsync(criteria, ct);
            var stats = await SaveJobsAsync(userId, provider.ProviderKey, jobs,
                preference.Id, existingBefore, executionId, ct);

            connection ??= new JobSourceConnection
            {
                UserId = userId,
                ProviderKey = provider.ProviderKey
            };
            if (db.Entry(connection).State == EntityState.Detached)
                db.JobSourceConnections.Add(connection);
            connection.Status = "Connected";
            connection.AuthenticationMethod = "RapidAPI key";
            connection.ErrorMessage = null;
            connection.LastSyncDate = DateTime.UtcNow;
            connection.UpdatedDate = DateTime.UtcNow;

            sync.Status = "Completed";
            sync.JobsDiscovered = stats.JobsAdded;
            sync.DuplicateRecordsSkipped = stats.DuplicatesSkipped;
            sync.CompletedDate = DateTime.UtcNow;
            db.AutomationLogs.Add(new AutomationLog
            {
                UserId = userId,
                Event = "JobDiscovery",
                Level = "Info",
                Message = $"{provider.ProviderKey} discovery completed. {stats.JobsAdded} jobs added, {stats.DuplicatesSkipped} duplicates skipped."
            });
            await db.SaveChangesAsync(ct);
            var existingAfter = await db.DiscoveredJobs.CountAsync(x => x.UserId == userId, ct);
            logger.LogInformation(
                "Discovery diagnostic {ExecutionId} UserId={UserId} PreferenceId={PreferenceId} Provider={Provider} Fetched={Fetched} ExistingBefore={ExistingBefore} Invalid={Invalid} InBatchDuplicates={InBatchDuplicates} CurrentUserDatabaseDuplicates={CurrentUserDatabaseDuplicates} Matched={Matched} Inserted={Inserted} ExistingAfter={ExistingAfter}",
                executionId, userId, preference.Id, provider.ProviderKey, jobs.Count,
                existingBefore, stats.InvalidRecords, stats.InBatchDuplicates,
                stats.CurrentUserDatabaseDuplicates, stats.MatchedJobs, stats.JobsAdded,
                existingAfter);
            return new(true, stats.JobsAdded, stats.DuplicatesSkipped,
                null, null, jobs.Count, stats.MatchedJobs, stats.ExistingJobsMatched,
                stats.UnmatchedJobs, stats.InvalidRecords, stats.InBatchDuplicates,
                stats.CrossProviderDuplicates, stats.CurrentUserDatabaseDuplicates);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var statusCode = ex switch
            {
                HttpRequestException httpException when httpException.StatusCode.HasValue =>
                    (int)httpException.StatusCode.Value,
                TaskCanceledException when !ct.IsCancellationRequested => 504,
                InvalidOperationException invalidOperation when
                    invalidOperation.Message.Contains("API key", StringComparison.OrdinalIgnoreCase) => 503,
                InvalidOperationException => 400,
                _ => 502
            };
            var rawMessage = ex is TaskCanceledException && !ct.IsCancellationRequested
                ? $"{provider.ProviderKey} request timed out."
                : ex.Message;
            var message = rawMessage.Length > 1200 ? rawMessage[..1200] : rawMessage;
            connection ??= new JobSourceConnection
            {
                UserId = userId,
                ProviderKey = provider.ProviderKey
            };
            if (db.Entry(connection).State == EntityState.Detached)
                db.JobSourceConnections.Add(connection);
            if (validateConnection)
                connection.Status = "Error";
            connection.AuthenticationMethod = "RapidAPI key";
            connection.ErrorMessage = message;
            connection.UpdatedDate = DateTime.UtcNow;
            sync.Status = "Failed";
            sync.ErrorMessage = message;
            sync.CompletedDate = DateTime.UtcNow;
            db.AutomationLogs.Add(new AutomationLog
            {
                UserId = userId,
                Event = "ProviderSyncFailed",
                Level = "Error",
                Message = $"{provider.ProviderKey} discovery failed. HTTP status: {statusCode}.",
                Details = message
            });
            await db.SaveChangesAsync(CancellationToken.None);
            logger.LogWarning(ex, "Provider {Provider} discovery failed for user {UserId}.",
                provider.ProviderKey, userId);
            return new(false, 0, 0, message, statusCode);
        }
    }

    private (string? ApiKey, string? Host) DecryptJSearchConfiguration(string? encryptedConfiguration)
    {
        if (string.IsNullOrWhiteSpace(encryptedConfiguration))
            return (null, null);
        try
        {
            var protector = dataProtectionProvider.CreateProtector(JSearchProtectorPurpose);
            var json = protector.Unprotect(encryptedConfiguration);
            var config = JsonSerializer.Deserialize<JSearchStoredConfiguration>(json);
            return (config?.ApiKey, config?.Host);
        }
        catch (CryptographicException)
        {
            return (null, null);
        }
    }

    private sealed class JSearchStoredConfiguration
    {
        public string? ApiKey { get; set; }
        public string? Host { get; set; }
    }

    private async Task<SaveJobsStats> SaveJobsAsync(
        int userId,
        string providerKey,
        IReadOnlyList<DiscoveredProviderJob> jobs,
        int preferenceId,
        int existingBefore,
        Guid executionId,
        CancellationToken ct)
    {
        var added = 0;
        var duplicates = 0;
        var matched = 0;
        var existingMatched = 0;
        var invalid = 0;
        var valid = 0;
        var inBatchDuplicates = 0;
        var crossProviderDuplicates = 0;
        var currentUserDatabaseDuplicates = 0;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var urls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fingerprints = new HashSet<string>(StringComparer.Ordinal);

        foreach (var job in jobs)
        {
            if (string.IsNullOrWhiteSpace(job.Title) || string.IsNullOrWhiteSpace(job.CompanyName))
            {
                invalid++;
                continue;
            }
            valid++;

            var url = NormalizeUrl(job.SourceUrl);
            var fingerprint = JobMatchingService.ComputeFingerprint(job.CompanyName, job.Title, job.Location);
            var (score, reasons) = await matchingService.ScoreProviderJobAsync(userId, job, ct);
            if (score >= 20)
                matched++;
            var externalDuplicate = !string.IsNullOrWhiteSpace(job.ExternalJobId) && !ids.Add(job.ExternalJobId);
            var urlDuplicate = url != null && !urls.Add(url);
            var fingerprintDuplicate = !fingerprints.Add(fingerprint);
            var duplicateInBatch = externalDuplicate || urlDuplicate;
            if (duplicateInBatch)
                inBatchDuplicates++;
            else if (fingerprintDuplicate)
            {
                // Same-provider distinct external IDs can be distinct postings.
                // A fingerprint collision is only an in-batch duplicate when the
                // provider record has no external ID.
                if (string.IsNullOrWhiteSpace(job.ExternalJobId))
                    inBatchDuplicates++;
                else
                    duplicateInBatch = false;
            }
            var existing = await db.DiscoveredJobs.FirstOrDefaultAsync(x =>
                    x.UserId == userId &&
                    ((job.ExternalJobId != null &&
                      x.SourceProvider == providerKey &&
                      x.ExternalJobId == job.ExternalJobId) ||
                     (url != null && x.SourceUrl == url) ||
                     (x.JobFingerprint == fingerprint &&
                      (x.SourceProvider != providerKey ||
                       string.IsNullOrWhiteSpace(job.ExternalJobId) ||
                       string.IsNullOrWhiteSpace(x.ExternalJobId)))), ct);
            if (duplicateInBatch || existing != null)
            {
                duplicates++;
                if (existing != null)
                {
                    currentUserDatabaseDuplicates++;
                    existing.MatchScore = score;
                    existing.MatchReasons = JsonSerializer.Serialize(reasons);
                    existing.UpdatedDate = DateTime.UtcNow;
                }
                if (existing != null && existing.SourceProvider != providerKey)
                    crossProviderDuplicates++;
                if (existing != null && score >= 20) existingMatched++;
                continue;
            }

            if (score < 20)
                continue;

            db.DiscoveredJobs.Add(new DiscoveredJob
            {
                UserId = userId,
                Title = job.Title,
                CompanyName = job.CompanyName,
                Location = job.Location,
                JobType = job.JobType,
                Description = job.Description,
                ContactEmail = null,
                SourceUrl = url,
                SourceProvider = providerKey,
                ExternalJobId = job.ExternalJobId,
                CompanyLogo = job.CompanyLogo,
                City = job.City,
                Country = job.Country,
                Publisher = job.Publisher,
                IsRemote = job.IsRemote,
                PublishedDate = job.PublishedDate,
                MatchScore = score,
                MatchReasons = JsonSerializer.Serialize(reasons),
                JobFingerprint = fingerprint,
                Status = "Pending"
            });
            added++;
        }

        var stats = new SaveJobsStats(added, duplicates, matched, existingMatched,
            valid - matched,
            invalid, inBatchDuplicates, crossProviderDuplicates,
            currentUserDatabaseDuplicates);
        logger.LogInformation(
            "Discovery save diagnostic {ExecutionId} UserId={UserId} PreferenceId={PreferenceId} Provider={Provider} Fetched={Fetched} ExistingBefore={ExistingBefore} Invalid={Invalid} InBatchDuplicates={InBatchDuplicates} CurrentUserDatabaseDuplicates={CurrentUserDatabaseDuplicates} Matched={Matched} Inserted={Inserted}",
            executionId, userId, preferenceId, providerKey, jobs.Count,
            existingBefore, invalid, inBatchDuplicates,
            currentUserDatabaseDuplicates, matched, added);
        return stats;
    }

    private sealed record SaveJobsStats(
        int JobsAdded,
        int DuplicatesSkipped,
        int MatchedJobs,
        int ExistingJobsMatched,
        int UnmatchedJobs,
        int InvalidRecords,
        int InBatchDuplicates,
        int CrossProviderDuplicates,
        int CurrentUserDatabaseDuplicates);

    private static string? NormalizeUrl(string? sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(sourceUrl) ||
            !Uri.TryCreate(sourceUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;
        var builder = new UriBuilder(uri) { Fragment = "" };
        return builder.Uri.AbsoluteUri.TrimEnd('/');
    }

    private static List<string> Deserialize(string value)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<string>>(value) ?? [])
                .SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (JsonException) { return []; }
    }

    private static List<string> ParseBoardIdentifiers(string? accountLabel)
    {
        if (string.IsNullOrWhiteSpace(accountLabel))
            return [];
        return accountLabel.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
