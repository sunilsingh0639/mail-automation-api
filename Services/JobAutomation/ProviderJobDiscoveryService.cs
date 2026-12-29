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
    int? HttpStatusCode = null);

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
        return await DiscoverProviderAsync(userId, provider, validateConnection: true, ct);
    }

    public async Task<ProviderDiscoveryResult> DiscoverConnectedAsync(
        int userId,
        CancellationToken ct = default)
    {
        var totalAdded = 0;
        var totalDuplicates = 0;
        var errors = new List<string>();
        var connections = await db.JobSourceConnections
            .Where(x => x.UserId == userId && x.IsEnabled && x.Status == "Connected")
            .ToListAsync(ct);

        foreach (var connection in connections)
        {
            var provider = providers.FirstOrDefault(x =>
                x.ProviderKey.Equals(connection.ProviderKey, StringComparison.OrdinalIgnoreCase));
            if (provider == null)
            {
                var message = $"Provider '{connection.ProviderKey}' is no longer registered.";
                connection.ErrorMessage = message;
                await db.SaveChangesAsync(ct);
                errors.Add(message);
                continue;
            }

            var result = await DiscoverProviderAsync(userId, provider, validateConnection: false, ct);
            totalAdded += result.JobsAdded;
            totalDuplicates += result.DuplicatesSkipped;
            if (!result.Success && result.ErrorMessage != null)
                errors.Add($"{provider.ProviderKey}: {result.ErrorMessage}");
        }

        return new(errors.Count == 0, totalAdded, totalDuplicates,
            errors.Count == 0 ? null : string.Join("; ", errors));
    }

    private async Task<ProviderDiscoveryResult> DiscoverProviderAsync(
        int userId,
        IJobDiscoveryProvider provider,
        bool validateConnection,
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
            var jobs = await provider.DiscoverAsync(criteria, ct);
            var (jobsAdded, duplicatesSkipped) = await SaveJobsAsync(userId, provider.ProviderKey, jobs, ct);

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
            sync.JobsDiscovered = jobsAdded;
            sync.DuplicateRecordsSkipped = duplicatesSkipped;
            sync.CompletedDate = DateTime.UtcNow;
            db.AutomationLogs.Add(new AutomationLog
            {
                UserId = userId,
                Event = "JobDiscovery",
                Level = "Info",
                Message = $"JSearch discovery completed. {jobsAdded} jobs added, {duplicatesSkipped} duplicates skipped."
            });
            await db.SaveChangesAsync(ct);
            return new(true, jobsAdded, duplicatesSkipped);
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
                ? "JSearch request timed out."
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
                Message = $"JSearch discovery failed. HTTP status: {statusCode}.",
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

    private async Task<(int jobsAdded, int duplicatesSkipped)> SaveJobsAsync(
        int userId,
        string providerKey,
        IReadOnlyList<DiscoveredProviderJob> jobs,
        CancellationToken ct)
    {
        var added = 0;
        var duplicates = 0;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var urls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fingerprints = new HashSet<string>(StringComparer.Ordinal);

        foreach (var job in jobs)
        {
            if (string.IsNullOrWhiteSpace(job.Title) || string.IsNullOrWhiteSpace(job.CompanyName))
                continue;

            var url = NormalizeUrl(job.SourceUrl);
            var fingerprint = JobMatchingService.ComputeFingerprint(job.CompanyName, job.Title, job.Location);
            var duplicateInBatch =
                (!string.IsNullOrWhiteSpace(job.ExternalJobId) && !ids.Add(job.ExternalJobId)) ||
                (url != null && !urls.Add(url)) ||
                !fingerprints.Add(fingerprint);
            if (duplicateInBatch || await db.DiscoveredJobs.AnyAsync(x =>
                    x.UserId == userId &&
                    ((job.ExternalJobId != null &&
                      x.SourceProvider == providerKey &&
                      x.ExternalJobId == job.ExternalJobId) ||
                     (url != null && x.SourceUrl == url) ||
                     x.JobFingerprint == fingerprint), ct))
            {
                duplicates++;
                continue;
            }

            var (score, reasons) = await matchingService.ScoreProviderJobAsync(userId, job, ct);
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

        return (added, duplicates);
    }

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
        try { return JsonSerializer.Deserialize<List<string>>(value) ?? []; }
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
