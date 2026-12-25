using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.DTOs.JobAutomation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers.JobAutomation;

[ApiController]
[Authorize(Roles = "SuperAdmin")]
[Route("api/admin/job-automation")]
public class AdminJobAutomationController(
    CareerMailerDbContext db,
    IConfiguration config) : ControllerBase
{
    private bool FeatureEnabled => config.GetValue<bool>("JobAutomation:Enabled", true);

    [HttpGet("users")]
    public async Task<IActionResult> GetUserSummaries([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        if (!FeatureEnabled)
            return StatusCode(503, new ApiResponse<object>(false, "Smart Job Automation is disabled.", null));

        var users = await db.Users
            .Where(x => x.Role == "User" && !x.IsDeleted)
            .OrderBy(x => x.FullName)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync();

        var userIds = users.Select(x => x.Id).ToList();

        var settingsMap = await db.AutomationSettings
            .Where(x => userIds.Contains(x.UserId))
            .ToDictionaryAsync(x => x.UserId);

        var hiringCounts = await db.HiringPosts
            .Where(x => userIds.Contains(x.UserId) && x.IsActive)
            .GroupBy(x => x.UserId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        var discoveryCounts = await db.DiscoveredJobs
            .Where(x => userIds.Contains(x.UserId))
            .GroupBy(x => x.UserId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        var appCounts = await db.JobApplications
            .Where(x => userIds.Contains(x.UserId))
            .GroupBy(x => x.UserId)
            .Select(g => new { g.Key, Total = g.Count(), Sent = g.Count(a => a.Status == "Sent") })
            .ToDictionaryAsync(x => x.Key);

        var lastActivity = await db.AutomationLogs
            .Where(x => userIds.Contains(x.UserId))
            .GroupBy(x => x.UserId)
            .Select(g => new { g.Key, Last = g.Max(l => l.CreatedDate) })
            .ToDictionaryAsync(x => x.Key, x => (DateTime?)x.Last);

        var total = await db.Users.CountAsync(x => x.Role == "User" && !x.IsDeleted);

        var summaries = users.Select(u => new AdminAutomationUserSummary(
            u.Id, u.Email, u.FullName,
            settingsMap.TryGetValue(u.Id, out var s) && s.IsEnabled,
            hiringCounts.GetValueOrDefault(u.Id),
            discoveryCounts.GetValueOrDefault(u.Id),
            appCounts.TryGetValue(u.Id, out var a) ? a.Total : 0,
            appCounts.TryGetValue(u.Id, out var a2) ? a2.Sent : 0,
            lastActivity.GetValueOrDefault(u.Id)
        )).ToList();

        return Ok(new ApiResponse<PagedResult<AdminAutomationUserSummary>>(true, "User summaries loaded",
            new PagedResult<AdminAutomationUserSummary>(summaries, total, page, pageSize)));
    }

    [HttpGet("users/{userId}/logs")]
    public async Task<IActionResult> GetUserLogs(int userId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        if (!FeatureEnabled)
            return StatusCode(503, new ApiResponse<object>(false, "Smart Job Automation is disabled.", null));

        var total = await db.AutomationLogs.CountAsync(x => x.UserId == userId);
        var items = await db.AutomationLogs.Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedDate)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AutomationLogDto(x.Id, x.Event, x.Level, x.Message, x.Details, x.JobTitle, x.CompanyName, x.HangfireJobId, x.CreatedDate))
            .ToListAsync();

        return Ok(new ApiResponse<PagedResult<AutomationLogDto>>(true, "Logs loaded",
            new PagedResult<AutomationLogDto>(items, total, page, pageSize)));
    }

    [HttpGet("stats")]
    public async Task<IActionResult> GetGlobalStats()
    {
        if (!FeatureEnabled)
            return StatusCode(503, new ApiResponse<object>(false, "Smart Job Automation is disabled.", null));

        var stats = new
        {
            TotalUsersWithAutomation = await db.AutomationSettings.CountAsync(x => x.IsEnabled),
            TotalHiringPosts = await db.HiringPosts.CountAsync(x => x.IsActive),
            TotalDiscoveredJobs = await db.DiscoveredJobs.CountAsync(),
            TotalApplications = await db.JobApplications.CountAsync(),
            SentApplications = await db.JobApplications.CountAsync(x => x.Status == "Sent"),
            FailedApplications = await db.JobApplications.CountAsync(x => x.Status == "Failed"),
            TodayApplications = await db.JobApplications.CountAsync(x => x.CreatedDate >= DateTime.UtcNow.Date)
        };
        return Ok(new ApiResponse<object>(true, "Global stats loaded", stats));
    }
}
