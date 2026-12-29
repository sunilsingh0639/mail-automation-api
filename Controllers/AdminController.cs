using System.Text;
using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Entities;
using mail_automation.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers;

[ApiController]
[Authorize(Roles = "SuperAdmin")]
[Route("api/admin")]
public class AdminController(
    CareerMailerDbContext db,
    ICurrentUserService current,
    IActivityLogService activityLog,
    ILogger<AdminController> logger) : ControllerBase
{
    // ── Dashboard ──────────────────────────────────────────────────────────────

    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard()
    {
        var users = db.Users.Where(x => x.Role == "User" && !x.IsDeleted);
        var totalUsers = await users.CountAsync();
        var activeUsers = await users.CountAsync(x => x.IsActive);
        var inactiveUsers = totalUsers - activeUsers;

        var smtpConfigs = await db.UserSmtpConfigurations.ToListAsync();
        var smtpConfigured = smtpConfigs.Count(x => x.IsConfigured);
        var smtpReauth = smtpConfigs.Count(x => x.RequiresReauthentication);
        var smtpNotConfigured = totalUsers - smtpConfigured;

        var history = db.EmailHistory;
        var totalEmails = await history.CountAsync();
        var successEmails = await history.CountAsync(x => x.SubmissionStatus.ToLower() == "sent");
        var failedEmails = await history.CountAsync(x => x.SubmissionStatus.ToLower() == "failed" || x.SubmissionStatus.ToLower() == "unknown");
        var pendingEmails = await history.CountAsync(x => x.SubmissionStatus.ToLower() == "pending" || x.SubmissionStatus.ToLower() == "processing");
        var today = DateTime.UtcNow.Date;
        var emailsToday = await history.CountAsync(x => x.CreatedDate >= today);

        // Charts
        var since = DateTime.UtcNow.Date.AddDays(-6);
        var recentHistory = await history.Where(x => x.CreatedDate >= since).ToListAsync();
        var daily = Enumerable.Range(0, 7).Select(i =>
        {
            var date = since.AddDays(i);
            var day = recentHistory.Where(x => x.CreatedDate.Date == date).ToList();
            return new
            {
                date = date.ToString("MMM d"),
                sent = day.Count(x => x.SubmissionStatus.Equals("Sent", StringComparison.OrdinalIgnoreCase)),
                failed = day.Count(x => x.SubmissionStatus.Equals("Failed", StringComparison.OrdinalIgnoreCase) || x.SubmissionStatus.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            };
        });

        var statusDist = await history.GroupBy(x => x.SubmissionStatus)
            .Select(x => new { name = x.Key, value = x.Count() }).ToListAsync();

        var userActivity = await db.EmailHistory
            .Join(db.Users, h => h.UserId, u => u.Id, (h, u) => new { h, u })
            .GroupBy(x => new { x.u.Id, x.u.FullName })
            .Select(x => new { name = x.Key.FullName, emails = x.Count() })
            .OrderByDescending(x => x.emails).Take(10).ToListAsync();

        var regActivity = await db.Users.Where(x => x.Role == "User" && !x.IsDeleted && x.CreatedDate >= since)
            .GroupBy(x => x.CreatedDate.Date)
            .Select(x => new { date = x.Key, count = x.Count() }).ToListAsync();
        var regChart = Enumerable.Range(0, 7).Select(i =>
        {
            var date = since.AddDays(i);
            return new { date = date.ToString("MMM d"), count = regActivity.FirstOrDefault(x => x.date == date)?.count ?? 0 };
        });

        // Recent users
        var recentUsers = await db.Users.Where(x => x.Role == "User" && !x.IsDeleted)
            .OrderByDescending(x => x.CreatedDate).Take(5)
            .Select(x => new { x.Id, x.FullName, x.Email, x.IsActive, x.CreatedDate, x.LastLoginAt })
            .ToListAsync();

        // Recent email activity
        var recentEmails = await db.EmailHistory
            .Join(db.Users, h => h.UserId, u => u.Id, (h, u) => new { h, userName = u.FullName })
            .OrderByDescending(x => x.h.CreatedDate).Take(8)
            .Select(x => new
            {
                x.h.Id, x.h.SenderEmail, x.h.RecipientEmail, x.h.Subject,
                x.h.SubmissionStatus, x.h.CreatedDate, x.userName
            }).ToListAsync();

        return Ok(new ApiResponse<object>(true, "Dashboard loaded", new
        {
            stats = new
            {
                totalUsers, activeUsers, inactiveUsers,
                smtpConfigured, smtpNotConfigured, smtpReauth,
                totalEmails, successEmails, failedEmails, pendingEmails, emailsToday
            },
            charts = new { daily, statusDist, userActivity, regChart },
            recentUsers,
            recentEmails
        }));
    }

    // ── User Management ────────────────────────────────────────────────────────

    [HttpGet("users")]
    public async Task<IActionResult> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 15,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] string? smtpStatus = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Users.Where(x => x.Role == "User" && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(x => x.FullName.Contains(search) || x.Email.Contains(search));
        if (status == "active") query = query.Where(x => x.IsActive);
        else if (status == "inactive") query = query.Where(x => !x.IsActive);

        var total = await query.CountAsync();
        var users = await query.OrderByDescending(x => x.CreatedDate)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        var userIds = users.Select(x => x.Id).ToList();
        var smtpConfigs = await db.UserSmtpConfigurations.Where(x => userIds.Contains(x.UserId)).ToListAsync();
        var resumes = await db.Resumes.Where(x => userIds.Contains(x.UserId) && x.IsActive).Select(x => x.UserId).Distinct().ToListAsync();
        var emailStats = await db.EmailHistory.Where(x => userIds.Contains(x.UserId))
            .GroupBy(x => x.UserId)
            .Select(x => new
            {
                UserId = x.Key,
                Total = x.Count(),
                Sent = x.Count(h => h.SubmissionStatus.ToLower() == "sent"),
                Failed = x.Count(h => h.SubmissionStatus.ToLower() == "failed" || h.SubmissionStatus.ToLower() == "unknown")
            }).ToListAsync();

        var items = users.Select(u =>
        {
            var smtp = smtpConfigs.FirstOrDefault(s => s.UserId == u.Id);
            var smtpSt = smtp == null ? "Not Configured"
                : smtp.RequiresReauthentication ? "Reauth Required"
                : smtp.IsConfigured ? "Configured" : "Not Configured";
            if (smtpStatus != null && !smtpSt.Equals(smtpStatus, StringComparison.OrdinalIgnoreCase)) return null;
            var stats = emailStats.FirstOrDefault(e => e.UserId == u.Id);
            return (object?)new AdminUserListItem(
                u.Id, u.FullName, u.Email, u.MobileNumber, u.IsActive,
                u.SmartJobAutomationEnabled, smtpSt, resumes.Contains(u.Id),
                stats?.Total ?? 0, stats?.Sent ?? 0, stats?.Failed ?? 0,
                u.CreatedDate, u.LastLoginAt);
        }).Where(x => x != null).ToList();

        return Ok(new { success = true, data = items, page, pageSize, total, totalPages = (int)Math.Ceiling(total / (double)pageSize) });
    }

    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FullName))
            return BadRequest(new ApiResponse<object>(false, "Full name is required.", null));
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
            return BadRequest(new ApiResponse<object>(false, "A valid email address is required.", null));
        if (request.Password != request.ConfirmPassword)
            return BadRequest(new ApiResponse<object>(false, "Passwords do not match.", null));
        if (!PasswordHelper.IsValidPassword(request.Password))
            return BadRequest(new ApiResponse<object>(false, "Password must be at least 8 characters with uppercase, lowercase, digit, and special character.", null));

        var email = request.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(x => x.Email.ToLower() == email && !x.IsDeleted))
            return Conflict(new ApiResponse<object>(false, "An account with this email already exists.", null));

        var user = new User
        {
            FullName = request.FullName.Trim(),
            Email = email,
            PasswordHash = PasswordHelper.Hash(request.Password),
            MobileNumber = request.MobileNumber?.Trim(),
            Role = "User",
            IsActive = request.IsActive,
            MustChangePassword = true,
            SmartJobAutomationEnabled = request.SmartJobAutomationEnabled,
            CreatedBy = current.UserId,
            CreatedDate = DateTime.UtcNow,
            UpdatedDate = DateTime.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        await activityLog.LogAsync(user.Id, "UserCreated", $"Created by admin {current.UserId}", HttpContext.Connection.RemoteIpAddress?.ToString());
        await activityLog.LogAsync(current.UserId, "AdminCreatedUser", $"Created user {user.Email}", HttpContext.Connection.RemoteIpAddress?.ToString());

        logger.LogInformation("Admin {AdminId} created user {UserId} ({Email})", current.UserId, user.Id, user.Email);
        return Ok(new ApiResponse<object>(true, "User created successfully.", new { user.Id, user.FullName, user.Email, user.IsActive }));
    }

    [HttpGet("users/{id:int}")]
    public async Task<IActionResult> GetUser(int id)
    {
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.Role == "User" && !x.IsDeleted);
        if (user == null) return NotFound(new ApiResponse<object>(false, "User not found.", null));

        var smtp = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == id);
        var smtpSt = smtp == null ? "Not Configured"
            : smtp.RequiresReauthentication ? "Reauth Required"
            : smtp.IsConfigured ? "Configured" : "Not Configured";
        var hasResume = await db.Resumes.AnyAsync(x => x.UserId == id && x.IsActive);
        var history = db.EmailHistory.Where(x => x.UserId == id);
        var total = await history.CountAsync();
        var sent = await history.CountAsync(x => x.SubmissionStatus.ToLower() == "sent");
        var failed = await history.CountAsync(x => x.SubmissionStatus.ToLower() == "failed" || x.SubmissionStatus.ToLower() == "unknown");
        var pending = await history.CountAsync(x => x.SubmissionStatus.ToLower() == "pending" || x.SubmissionStatus.ToLower() == "processing");

        await activityLog.LogAsync(current.UserId, "AdminViewedUser", $"Viewed user {user.Email}", HttpContext.Connection.RemoteIpAddress?.ToString());

        return Ok(new ApiResponse<object>(true, "User loaded.", new AdminUserDetail(
            user.Id, user.FullName, user.Email, user.MobileNumber, user.IsActive,
            user.SmartJobAutomationEnabled, user.MustChangePassword, smtpSt, hasResume, total, sent, failed, pending,
            user.CreatedDate, user.LastLoginAt, user.CreatedBy)));
    }

    [HttpPut("users/{id:int}")]
    public async Task<IActionResult> UpdateUser(int id, [FromBody] UpdateUserRequest request)
    {
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.Role == "User" && !x.IsDeleted);
        if (user == null) return NotFound(new ApiResponse<object>(false, "User not found.", null));
        if (string.IsNullOrWhiteSpace(request.FullName))
            return BadRequest(new ApiResponse<object>(false, "Full name is required.", null));

        user.FullName = request.FullName.Trim();
        user.MobileNumber = request.MobileNumber?.Trim();
        user.IsActive = request.IsActive;
        user.SmartJobAutomationEnabled = request.SmartJobAutomationEnabled;
        user.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await activityLog.LogAsync(current.UserId, "AdminUpdatedUser", $"Updated user {user.Email}", HttpContext.Connection.RemoteIpAddress?.ToString());

        return Ok(new ApiResponse<object>(true, "User updated.", null));
    }

    [HttpPatch("users/{id:int}/status")]
    public async Task<IActionResult> SetStatus(int id, [FromBody] SetStatusRequest request)
    {
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.Role == "User" && !x.IsDeleted);
        if (user == null) return NotFound(new ApiResponse<object>(false, "User not found.", null));

        user.IsActive = request.IsActive;
        user.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var action = request.IsActive ? "AccountActivated" : "AccountDeactivated";
        await activityLog.LogAsync(user.Id, action, $"By admin {current.UserId}", HttpContext.Connection.RemoteIpAddress?.ToString());
        await activityLog.LogAsync(current.UserId, $"Admin{action}", $"User {user.Email}", HttpContext.Connection.RemoteIpAddress?.ToString());

        return Ok(new ApiResponse<object>(true, request.IsActive ? "User activated." : "User deactivated.", null));
    }

    [HttpPost("users/{id:int}/reset-password")]
    public async Task<IActionResult> ResetPassword(int id, [FromBody] ResetUserPasswordRequest request)
    {
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.Role == "User" && !x.IsDeleted);
        if (user == null) return NotFound(new ApiResponse<object>(false, "User not found.", null));
        if (request.NewPassword != request.ConfirmPassword)
            return BadRequest(new ApiResponse<object>(false, "Passwords do not match.", null));
        if (!PasswordHelper.IsValidPassword(request.NewPassword))
            return BadRequest(new ApiResponse<object>(false, "Password must be at least 8 characters with uppercase, lowercase, digit, and special character.", null));

        user.PasswordHash = PasswordHelper.Hash(request.NewPassword);
        user.MustChangePassword = true;
        user.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await activityLog.LogAsync(user.Id, "PasswordReset", $"Reset by admin {current.UserId}", HttpContext.Connection.RemoteIpAddress?.ToString());
        await activityLog.LogAsync(current.UserId, "AdminResetPassword", $"Reset password for {user.Email}", HttpContext.Connection.RemoteIpAddress?.ToString());

        return Ok(new ApiResponse<object>(true, "Password reset. User must change password on next login.", null));
    }

    [HttpDelete("users/{id:int}")]
    public async Task<IActionResult> DeleteUser(int id)
    {
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.Role == "User" && !x.IsDeleted);
        if (user == null) return NotFound(new ApiResponse<object>(false, "User not found.", null));

        // Soft delete
        user.IsDeleted = true;
        user.IsActive = false;
        user.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await activityLog.LogAsync(current.UserId, "AdminDeletedUser", $"Deleted user {user.Email}", HttpContext.Connection.RemoteIpAddress?.ToString());

        return Ok(new ApiResponse<object>(true, "User deleted.", null));
    }

    // ── User Detail Tabs ───────────────────────────────────────────────────────

    [HttpGet("users/{id:int}/template")]
    public async Task<IActionResult> GetUserTemplate(int id)
    {
        await EnsureUserExistsAsync(id);
        var template = await db.MailTemplates.Where(x => x.UserId == id && x.IsActive)
            .OrderByDescending(x => x.UpdatedDate).FirstOrDefaultAsync();
        return Ok(new ApiResponse<object>(true, "Template loaded.", template));
    }

    [HttpGet("users/{id:int}/resumes")]
    public async Task<IActionResult> GetUserResumes(int id)
    {
        await EnsureUserExistsAsync(id);
        var resumes = await db.Resumes.Where(x => x.UserId == id && x.IsActive)
            .OrderByDescending(x => x.UpdatedDate).ToListAsync();
        return Ok(new ApiResponse<object>(true, "Resumes loaded.", resumes));
    }

    [HttpGet("users/{id:int}/resumes/{resumeId:int}/download")]
    public async Task<IActionResult> DownloadResume(int id, int resumeId)
    {
        await EnsureUserExistsAsync(id);
        var resume = await db.Resumes.FirstOrDefaultAsync(x => x.Id == resumeId && x.UserId == id);
        if (resume == null) return NotFound(new ApiResponse<object>(false, "Resume not found.", null));
        if (!System.IO.File.Exists(resume.FilePath)) return NotFound(new ApiResponse<object>(false, "Resume file not found.", null));
        await activityLog.LogAsync(current.UserId, "AdminDownloadedResume", $"Downloaded resume {resume.OriginalFileName} for user {id}", HttpContext.Connection.RemoteIpAddress?.ToString());
        return PhysicalFile(resume.FilePath, resume.ContentType, resume.OriginalFileName);
    }

    [HttpGet("users/{id:int}/email-history")]
    public async Task<IActionResult> GetUserEmailHistory(
        int id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 15,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        await EnsureUserExistsAsync(id);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.EmailHistory.Where(x => x.UserId == id);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.RecipientEmail.Contains(search) || x.Subject.Contains(search));
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
            query = query.Where(x => x.SubmissionStatus.ToLower() == status.ToLower());
        if (from.HasValue) query = query.Where(x => x.CreatedDate >= from.Value);
        if (to.HasValue) query = query.Where(x => x.CreatedDate <= to.Value);
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.CreatedDate).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return Ok(new { success = true, data = items, page, pageSize, total, totalPages = (int)Math.Ceiling(total / (double)pageSize) });
    }

    [HttpGet("users/{id:int}/smtp-status")]
    public async Task<IActionResult> GetUserSmtpStatus(int id)
    {
        await EnsureUserExistsAsync(id);
        var smtp = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == id);
        if (smtp == null)
            return Ok(new ApiResponse<object>(true, "SMTP not configured.", new { isConfigured = false }));

        return Ok(new ApiResponse<object>(true, "SMTP status loaded.", new
        {
            smtp.IsConfigured,
            smtp.RequiresReauthentication,
            smtp.SenderEmail,
            smtp.SenderDisplayName,
            smtp.Host,
            smtp.Port,
            smtp.SecurityType,
            smtp.LastTestedAt,
            smtp.UpdatedDate
            // AppPasswordEncrypted intentionally excluded
        }));
    }

    [HttpGet("users/{id:int}/activity-logs")]
    public async Task<IActionResult> GetUserActivityLogs(int id, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        await EnsureUserExistsAsync(id);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.ActivityLogs.Where(x => x.UserId == id);
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.CreatedDate).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return Ok(new { success = true, data = items, page, pageSize, total, totalPages = (int)Math.Ceiling(total / (double)pageSize) });
    }

    // ── All Email History ──────────────────────────────────────────────────────

    [HttpGet("email-history")]
    public async Task<IActionResult> AllEmailHistory(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 15,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] int? userId = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.EmailHistory.Join(db.Users, h => h.UserId, u => u.Id,
            (h, u) => new { h, userName = u.FullName, userEmail = u.Email });

        if (userId.HasValue) query = query.Where(x => x.h.UserId == userId.Value);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(x => x.h.RecipientEmail.Contains(search) || x.h.Subject.Contains(search) || x.userName.Contains(search));
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
            query = query.Where(x => x.h.SubmissionStatus.ToLower() == status.ToLower());
        if (from.HasValue) query = query.Where(x => x.h.CreatedDate >= from.Value);
        if (to.HasValue) query = query.Where(x => x.h.CreatedDate <= to.Value);

        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.h.CreatedDate)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.h.Id, x.userName, x.userEmail,
                x.h.SenderEmail, x.h.RecipientEmail, x.h.Subject,
                x.h.ResumeFileName, x.h.SubmissionStatus, x.h.CreatedDate,
                x.h.SentDate, x.h.MessageId, x.h.ErrorMessage
            }).ToListAsync();

        return Ok(new { success = true, data = items, page, pageSize, total, totalPages = (int)Math.Ceiling(total / (double)pageSize) });
    }

    [HttpGet("email-history/export")]
    public async Task<IActionResult> ExportEmailHistory([FromQuery] string? status = null, [FromQuery] int? userId = null)
    {
        var query = db.EmailHistory.Join(db.Users, h => h.UserId, u => u.Id,
            (h, u) => new { h, userName = u.FullName, userEmail = u.Email });
        if (userId.HasValue) query = query.Where(x => x.h.UserId == userId.Value);
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
            query = query.Where(x => x.h.SubmissionStatus.ToLower() == status.ToLower());
        var rows = await query.OrderByDescending(x => x.h.CreatedDate).ToListAsync();
        var csv = new StringBuilder("UserName,UserEmail,SenderEmail,RecipientEmail,Subject,Status,SentDate,Error\r\n");
        foreach (var row in rows)
            csv.AppendLine($"{Csv(row.userName)},{Csv(row.userEmail)},{Csv(row.h.SenderEmail)},{Csv(row.h.RecipientEmail)},{Csv(row.h.Subject)},{Csv(row.h.SubmissionStatus)},{Csv(row.h.SentDate?.ToString("O"))},{Csv(row.h.ErrorMessage)}");
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", "admin-email-history.csv");
    }

    [HttpGet("activity-logs")]
    public async Task<IActionResult> AllActivityLogs([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.ActivityLogs.Join(db.Users, l => l.UserId, u => u.Id,
            (l, u) => new { l, userName = u.FullName, userEmail = u.Email });
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.l.CreatedDate)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.l.Id, x.userName, x.userEmail, x.l.Action, x.l.Details, x.l.IpAddress, x.l.CreatedDate })
            .ToListAsync();
        return Ok(new { success = true, data = items, page, pageSize, total, totalPages = (int)Math.Ceiling(total / (double)pageSize) });
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private async Task EnsureUserExistsAsync(int id)
    {
        var exists = await db.Users.AnyAsync(x => x.Id == id && !x.IsDeleted);
        if (!exists) throw new KeyNotFoundException($"User {id} not found.");
    }

    private static string Csv(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
}

public record SetStatusRequest(bool IsActive);
