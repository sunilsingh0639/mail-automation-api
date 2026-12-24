using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers;

[ApiController]
[Authorize]
[Route("api/dashboard")]
public class DashboardController(CareerMailerDbContext db, ICurrentUserService current) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        var history = db.EmailHistory.Where(x => x.UserId == current.UserId);
        var result = new
        {
            TotalEmailsSent = await history.CountAsync(),
            SuccessfulEmailSubmissions = await history.CountAsync(x => x.SubmissionStatus.ToLower() == "sent"),
            FailedEmails = await history.CountAsync(x =>
                x.SubmissionStatus.ToLower() == "failed" || x.SubmissionStatus.ToLower() == "unknown"),
            PendingEmails = await history.CountAsync(x =>
                x.SubmissionStatus.ToLower() == "pending" || x.SubmissionStatus.ToLower() == "processing"),
            TotalMailTemplates = await db.MailTemplates.CountAsync(x => x.UserId == current.UserId && x.IsActive),
            TotalUploadedResumes = await db.Resumes.CountAsync(x => x.UserId == current.UserId && x.IsActive),
            UniqueRecipients = await history.Select(x => x.RecipientEmail).Distinct().CountAsync()
        };
        return Ok(new ApiResponse<object>(true, "Dashboard summary loaded", result));
    }

    [HttpGet("statistics")]
    public async Task<IActionResult> Statistics()
    {
        var since = DateTime.UtcNow.Date.AddDays(-6);
        var entries = await db.EmailHistory.Where(x => x.UserId == current.UserId && x.CreatedDate >= since).ToListAsync();
        var daily = Enumerable.Range(0, 7).Select(i =>
        {
            var date = since.AddDays(i);
            var day = entries.Where(x => x.CreatedDate.Date == date).ToList();
            return new
            {
                date = date.ToString("MMM d"),
                sent = day.Count(x => x.SubmissionStatus.Equals("Sent", StringComparison.OrdinalIgnoreCase)),
                failed = day.Count(x =>
                    x.SubmissionStatus.Equals("Failed", StringComparison.OrdinalIgnoreCase) ||
                    x.SubmissionStatus.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            };
        });
        var status = await db.EmailHistory.Where(x => x.UserId == current.UserId)
            .GroupBy(x => x.SubmissionStatus).Select(x => new { name = x.Key, value = x.Count() }).ToListAsync();
        return Ok(new ApiResponse<object>(true, "Statistics loaded", new { daily, status }));
    }

    [HttpGet("recent-activity")]
    public async Task<IActionResult> RecentActivity() => Ok(new ApiResponse<object>(true, "Recent activity loaded",
        await db.EmailHistory.Where(x => x.UserId == current.UserId)
            .OrderByDescending(x => x.CreatedDate).Take(8).ToListAsync()));
}
