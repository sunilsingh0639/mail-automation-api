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

        var jobTitles = Deserialize(prefs.JobTitles);
        var keywords = Deserialize(prefs.Keywords);
        var excludeKeywords = Deserialize(prefs.ExcludeKeywords);
        var locations = Deserialize(prefs.Locations);

        var query = db.HiringPosts.Where(x => x.UserId == userId && x.IsActive && x.Status != "Ignored");
        if (hiringPostId.HasValue) query = query.Where(x => x.Id == hiringPostId.Value);

        var posts = await query.ToListAsync(ct);
        int matched = 0, newDiscoveries = 0;

        foreach (var post in posts)
        {
            var (score, reasons) = ScorePost(post, jobTitles, keywords, excludeKeywords, locations);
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

    private static (int score, List<string> reasons) ScorePost(
        HiringPost post,
        List<string> jobTitles,
        List<string> keywords,
        List<string> excludeKeywords,
        List<string> locations)
    {
        var searchText = $"{post.Title} {post.Description} {post.CompanyName}".ToLowerInvariant();
        var reasons = new List<string>();

        foreach (var ex in excludeKeywords)
            if (searchText.Contains(ex.ToLowerInvariant())) return (0, []);

        int score = 0;

        foreach (var title in jobTitles)
        {
            if (searchText.Contains(title.ToLowerInvariant()))
            {
                score += 40;
                reasons.Add($"Title: {title}");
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

        if (locations.Count > 0 && !string.IsNullOrWhiteSpace(post.Location))
        {
            foreach (var loc in locations)
            {
                if (post.Location.Contains(loc, StringComparison.OrdinalIgnoreCase))
                {
                    score += 20;
                    reasons.Add($"Location: {loc}");
                    break;
                }
            }
        }
        else if (locations.Count == 0)
        {
            score += 10;
        }

        if (!string.IsNullOrWhiteSpace(post.ContactEmail)) score += 10;

        return (Math.Min(score, 100), reasons);
    }

    public static string ComputeFingerprint(string company, string title, string? location)
    {
        var raw = $"{company.Trim().ToLowerInvariant()}|{title.Trim().ToLowerInvariant()}|{(location ?? "").Trim().ToLowerInvariant()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private static List<string> Deserialize(string json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json, _json) ?? []; }
        catch { return []; }
    }
}
