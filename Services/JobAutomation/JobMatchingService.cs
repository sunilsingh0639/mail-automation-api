using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using mail_automation.Data;
using mail_automation.Entities.JobAutomation;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Services.JobAutomation;

public interface IJobMatchingService
{
    Task<(int matched, int newDiscoveries)> RunMatchingAsync(int userId, int? hiringPostId, CancellationToken ct = default);
    Task<(int score, List<string> reasons)> ScoreProviderJobAsync(
        int userId, DiscoveredProviderJob job, CancellationToken ct = default);
    Task RescoreUserJobsAsync(int userId, CancellationToken ct = default);
}

public class JobMatchingService(CareerMailerDbContext db, ILogger<JobMatchingService> logger) : IJobMatchingService
{
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    public async Task<(int matched, int newDiscoveries)> RunMatchingAsync(
        int userId, int? hiringPostId, CancellationToken ct = default)
    {
        var prefs = await db.JobPreferences.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (prefs == null)
        {
            logger.LogInformation("User {UserId} has no job preferences set. Skipping matching.", userId);
            return (0, 0);
        }

        var query = db.HiringPosts.Where(x => x.UserId == userId && x.IsActive && x.Status != "Ignored");
        if (hiringPostId.HasValue) query = query.Where(x => x.Id == hiringPostId.Value);

        var posts = await query.ToListAsync(ct);
        int matched = 0, newDiscoveries = 0;

        foreach (var post in posts)
        {
            var (score, reasons) = ScorePost(post, prefs);
            if (score < 20) continue;

            matched++;

            // Compute fingerprint for cross-source dedup
            var fingerprint = ComputeFingerprint(post.CompanyName, post.Title, post.Location);

            // Check by HiringPostId first, then by fingerprint
            var exists = await db.DiscoveredJobs.AnyAsync(
                x => x.UserId == userId &&
                     (x.HiringPostId == post.Id || x.JobFingerprint == fingerprint), ct);

            if (!exists)
            {
                db.DiscoveredJobs.Add(new DiscoveredJob
                {
                    UserId = userId,
                    HiringPostId = post.Id,
                    Title = post.Title,
                    CompanyName = post.CompanyName,
                    Location = post.Location,
                    JobType = post.JobType,
                    Description = post.Description,
                    ContactEmail = post.ContactEmail,
                    SourceUrl = post.SourceUrl,
                    MatchScore = score,
                    MatchReasons = JsonSerializer.Serialize(reasons),
                    JobFingerprint = fingerprint,
                    Status = "Pending"
                });
                newDiscoveries++;
            }
        }

        if (newDiscoveries > 0)
            await db.SaveChangesAsync(ct);

        // Always log the run (scheduler uses this count to enforce 5/day limit)
        db.AutomationLogs.Add(new AutomationLog
        {
            UserId = userId,
            Event = "MatchRun",
            Level = "Info",
            Message = $"Matching run complete. {matched} posts scored, {newDiscoveries} new discoveries."
        });
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Job matching for user {UserId}: {Matched} matched, {New} new.", userId, matched, newDiscoveries);
        return (matched, newDiscoveries);
    }

    public async Task<(int score, List<string> reasons)> ScoreProviderJobAsync(
        int userId,
        DiscoveredProviderJob job,
        CancellationToken ct = default)
    {
        var prefs = await db.JobPreferences.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (prefs == null)
            return (0, ["No job preferences are configured."]);

        return ScoreCandidate(job.Title, job.Description, job.CompanyName, job.Location,
            job.JobType, job.IsRemote, hasContactEmail: false, prefs, applyPreferenceFilters: true);
    }

    public async Task RescoreUserJobsAsync(int userId, CancellationToken ct = default)
    {
        var prefs = await db.JobPreferences.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (prefs == null) return;
        var jobs = await db.DiscoveredJobs.Where(x => x.UserId == userId).ToListAsync(ct);
        foreach (var job in jobs)
        {
            var (score, reasons) = ScoreCandidate(
                job.Title, job.Description, job.CompanyName, job.Location,
                job.JobType, job.IsRemote,
                !string.IsNullOrWhiteSpace(job.ContactEmail), prefs,
                applyPreferenceFilters: true);
            job.MatchScore = score;
            job.MatchReasons = JsonSerializer.Serialize(reasons);
            job.UpdatedDate = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
    }

    private static (int score, List<string> reasons) ScorePost(HiringPost post, JobPreference prefs) =>
        ScoreCandidate(post.Title, post.Description, post.CompanyName,
            post.Location, post.JobType, null, !string.IsNullOrWhiteSpace(post.ContactEmail), prefs,
            applyPreferenceFilters: false);

    private static (int score, List<string> reasons) ScoreCandidate(
        string jobTitleText,
        string? description,
        string companyName,
        string? location,
        string? jobType,
        bool? isRemote,
        bool hasContactEmail,
        JobPreference prefs,
        bool applyPreferenceFilters)
    {
        var jobTitles = Deserialize(prefs.JobTitles);
        var keywords = Deserialize(prefs.Keywords);
        var excludeKeywords = Deserialize(prefs.ExcludeKeywords);
        var locations = Deserialize(prefs.Locations);
        var preferredJobTypes = Deserialize(prefs.JobTypes);
        var searchText = $"{jobTitleText} {description} {companyName}".ToLowerInvariant();
        var reasons = new List<string>();

        foreach (var ex in excludeKeywords)
            if (searchText.Contains(ex.ToLowerInvariant())) return (0, []);

        int score = 0;

        foreach (var matchingTitle in jobTitles)
        {
            if (searchText.Contains(matchingTitle.ToLowerInvariant()))
            {
                score += 40;
                reasons.Add($"Title: {matchingTitle}");
                break;
            }
        }

        foreach (var kw in keywords)
        {
            if (searchText.Contains(kw.ToLowerInvariant()))
            {
                score += 15;
                reasons.Add($"Keyword: {kw}");
            }
        }

        if (locations.Count > 0)
        {
            var locationMatched = !string.IsNullOrWhiteSpace(location) &&
                locations.Any(loc => location.Contains(loc, StringComparison.OrdinalIgnoreCase));
            if (!locationMatched)
            {
                reasons.Add("Location does not match your preferred locations.");
                return (0, reasons);
            }
            var matchedLocation = locations.First(loc =>
                location!.Contains(loc, StringComparison.OrdinalIgnoreCase));
            score += 20;
            reasons.Add($"Location: {matchedLocation}");
        }
        else if (locations.Count == 0)
        {
            score += 10;
        }

        if (hasContactEmail) score += 10;

        if (applyPreferenceFilters && preferredJobTypes.Count > 0 && !string.IsNullOrWhiteSpace(jobType))
        {
            var normalizedJobType = NormalizeJobType(jobType);
            var normalizedPreferred = preferredJobTypes.Select(NormalizeJobType).ToList();
            if (normalizedPreferred.Contains("remote") && isRemote == true)
            {
                score += 10;
                reasons.Add("Employment type: Remote");
            }
            else if (normalizedPreferred.Contains(normalizedJobType))
            {
                score += 10;
                reasons.Add($"Employment type: {jobType}");
            }
            else if (normalizedJobType.Length > 0)
            {
                reasons.Add($"Employment type mismatch: {jobType}");
                return (0, reasons);
            }
        }

        var experience = applyPreferenceFilters
            ? ExtractExperienceRange($"{jobTitleText} {description}")
            : null;
        if (experience.HasValue)
        {
            if (experience.Value.Min > prefs.MaxExperienceYears ||
                experience.Value.Max < prefs.MinExperienceYears)
            {
                reasons.Add("Experience requirement does not match your preference.");
                return (0, reasons);
            }
            reasons.Add("Experience requirement is compatible.");
            score += 10;
        }

        return (Math.Min(score, 100), reasons);
    }

    private static string NormalizeJobType(string value)
    {
        var normalized = new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return normalized switch
        {
            "fulltime" => "fulltime",
            "parttime" => "parttime",
            "internship" => "internship",
            "contractor" => "contract",
            _ => normalized
        };
    }

    private static (decimal Min, decimal Max)? ExtractExperienceRange(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            text,
            @"(?<min>\d{1,2}(?:\.\d+)?)\s*(?:\+|to|-)?\s*(?<max>\d{1,2}(?:\.\d+)?)?\s*(?:years?|yrs?)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase |
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success || !decimal.TryParse(match.Groups["min"].Value,
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var min))
            return null;
        var max = match.Groups["max"].Success &&
                  decimal.TryParse(match.Groups["max"].Value,
                      System.Globalization.NumberStyles.Number,
                      System.Globalization.CultureInfo.InvariantCulture, out var parsedMax)
            ? parsedMax
            : min;
        return (min, Math.Max(min, max));
    }

    public static string ComputeFingerprint(string company, string title, string? location)
    {
        var raw = $"{company.Trim().ToLowerInvariant()}|{title.Trim().ToLowerInvariant()}|{(location ?? "").Trim().ToLowerInvariant()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private static List<string> Deserialize(string json)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<string>>(json, _json) ?? [])
                .SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch { return []; }
    }
}
