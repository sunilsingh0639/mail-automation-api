using System.Security.Claims;
using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Entities;
using mail_automation.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace mail_automation.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/auth")]
public class AuthController(
    CareerMailerDbContext db,
    IOptions<ApplicationAuthSettings> authOptions,
    IActivityLogService activityLog,
    ILogger<AuthController> logger) : ControllerBase
{
    [HttpGet("session")]
    public async Task<IActionResult> Session()
    {
        User? user = null;
        if (User.Identity?.IsAuthenticated == true &&
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            user = await db.Users.FirstOrDefaultAsync(x => x.Id == userId && !x.IsDeleted);
            if (user != null &&
                (!string.Equals(user.Email, User.FindFirstValue(ClaimTypes.Email), StringComparison.OrdinalIgnoreCase)
                 || !user.IsActive))
                user = null;
        }

        if (User.Identity?.IsAuthenticated == true && user == null)
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        string? senderEmail = null;
        if (user != null && user.Role == "User")
        {
            var smtp = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == user.Id);
            if (smtp?.IsConfigured == true) senderEmail = smtp.SenderEmail;
        }

        return Ok(new ApiResponse<object>(true, "Session loaded", new
        {
            authenticated = user != null,
            user = user == null ? null : new
            {
                email = user.Email,
                name = user.FullName,
                role = user.Role,
                mustChangePassword = user.MustChangePassword,
                smartJobAutomationEnabled = user.SmartJobAutomationEnabled
            },
            senderEmail
        }));
    }

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            return BadRequest(new ApiResponse<object>(false, "Email and password are required.", null));

        var email = request.Email.Trim().ToLowerInvariant();

        // Try DB user first (multi-user system)
        var dbUser = await db.Users.FirstOrDefaultAsync(x =>
            x.Email.ToLower() == email && !x.IsDeleted);

        if (dbUser != null)
        {
            if (!dbUser.IsActive)
                return Unauthorized(new ApiResponse<object>(false, "Your account has been deactivated. Contact the administrator.", null));

            if (!PasswordHelper.Verify(request.Password, dbUser.PasswordHash))
                return Unauthorized(new ApiResponse<object>(false, "Invalid email or password.", null));

            dbUser.LastLoginAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await activityLog.LogAsync(dbUser.Id, "Login", "User signed in", HttpContext.Connection.RemoteIpAddress?.ToString());

            await SignInUserAsync(dbUser);

            string? senderEmail = null;
            if (dbUser.Role == "User")
            {
                var smtp = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == dbUser.Id);
                if (smtp?.IsConfigured == true) senderEmail = smtp.SenderEmail;
            }

            logger.LogInformation("User {Email} ({Role}) signed in.", dbUser.Email, dbUser.Role);
            return Ok(new ApiResponse<object>(true, "Signed in.", new
            {
                user = new { email = dbUser.Email, name = dbUser.FullName, role = dbUser.Role, mustChangePassword = dbUser.MustChangePassword, smartJobAutomationEnabled = dbUser.SmartJobAutomationEnabled },
                senderEmail
            }));
        }

        // Fallback: legacy single-user config (ApplicationAuth) - creates/updates user record
        var configured = authOptions.Value;
        if (!string.IsNullOrWhiteSpace(configured.Email) &&
            string.Equals(email, configured.Email.Trim(), StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(configured.Password) &&
            request.Password == configured.Password)
        {
            // This path is kept for backward compat but should not be used once users are seeded
            return Unauthorized(new ApiResponse<object>(false, "Invalid email or password.", null));
        }

        return Unauthorized(new ApiResponse<object>(false, "Invalid email or password.", null));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        if (User.Identity?.IsAuthenticated == true &&
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            await activityLog.LogAsync(userId, "Logout", "User signed out", HttpContext.Connection.RemoteIpAddress?.ToString());
        }
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.NewPassword) || string.IsNullOrWhiteSpace(request.ConfirmPassword))
            return BadRequest(new ApiResponse<object>(false, "All fields are required.", null));
        if (request.NewPassword != request.ConfirmPassword)
            return BadRequest(new ApiResponse<object>(false, "Passwords do not match.", null));
        if (!PasswordHelper.IsValidPassword(request.NewPassword))
            return BadRequest(new ApiResponse<object>(false, "Password must be at least 8 characters with uppercase, lowercase, digit, and special character.", null));

        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Unauthorized(new ApiResponse<object>(false, "Not authenticated.", null));

        var user = await db.Users.FindAsync(userId);
        if (user == null || user.IsDeleted)
            return NotFound(new ApiResponse<object>(false, "User not found.", null));

        if (!string.IsNullOrWhiteSpace(request.CurrentPassword) &&
            !PasswordHelper.Verify(request.CurrentPassword, user.PasswordHash))
            return BadRequest(new ApiResponse<object>(false, "Current password is incorrect.", null));

        user.PasswordHash = PasswordHelper.Hash(request.NewPassword);
        user.MustChangePassword = false;
        user.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await activityLog.LogAsync(userId, "PasswordChanged", "Password changed", HttpContext.Connection.RemoteIpAddress?.ToString());

        // Re-sign in with updated claims
        await SignInUserAsync(user);
        return Ok(new ApiResponse<object>(true, "Password changed successfully.", null));
    }

    private async Task SignInUserAsync(User user)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.FullName),
            new Claim(ClaimTypes.Role, user.Role)
        };
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8) });
    }
}
