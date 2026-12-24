using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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
    ILogger<AuthController> logger) : ControllerBase
{
    [HttpGet("session")]
    public async Task<IActionResult> Session()
    {
        User? user = null;
        if (User.Identity?.IsAuthenticated == true &&
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            user = await db.Users.FirstOrDefaultAsync(x => x.Id == userId);
            if (user != null &&
                !string.Equals(user.Email, User.FindFirstValue(ClaimTypes.Email), StringComparison.OrdinalIgnoreCase))
                user = null;
        }

        if (User.Identity?.IsAuthenticated == true && user == null)
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        string? senderEmail = null;
        if (user != null)
        {
            var smtp = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == user.Id);
            if (smtp?.IsConfigured == true) senderEmail = smtp.SenderEmail;
        }

        return Ok(new ApiResponse<object>(true, "Session loaded", new
        {
            authenticated = user != null,
            user = user == null ? null : new { email = user.Email, name = user.DisplayName },
            senderEmail
        }));
    }

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var configured = authOptions.Value;
        if (string.IsNullOrWhiteSpace(configured.Email) || string.IsNullOrWhiteSpace(configured.Password))
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ApiResponse<object>(false, "Application login is not configured.", null));

        if (!CredentialsMatch(request.Email, request.Password, configured))
            return Unauthorized(new ApiResponse<object>(false, "Invalid email or password.", null));

        var email = configured.Email.Trim();
        var user = await db.Users.FirstOrDefaultAsync(x => x.Email == email);
        if (user == null)
        {
            user = new User { Email = email, DisplayName = email };
            db.Users.Add(user);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                user = await db.Users.FirstOrDefaultAsync(x => x.Email == email);
                if (user == null) throw;
            }
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.DisplayName)
        };
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8) });

        logger.LogInformation("Application operator signed in.");
        var smtp = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == user.Id);
        var senderEmail = smtp?.IsConfigured == true ? smtp.SenderEmail : null;
        return Ok(new ApiResponse<object>(true, "Signed in.", new
        {
            user = new { email = user.Email, name = user.DisplayName },
            senderEmail
        }));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    private static bool CredentialsMatch(string? email, string? password, ApplicationAuthSettings configured)
    {
        if (email == null || password == null) return false;

        var providedEmailHash = SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToUpperInvariant()));
        var configuredEmailHash = SHA256.HashData(Encoding.UTF8.GetBytes(configured.Email.Trim().ToUpperInvariant()));
        var providedPasswordHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        var configuredPasswordHash = SHA256.HashData(Encoding.UTF8.GetBytes(configured.Password));
        return CryptographicOperations.FixedTimeEquals(providedEmailHash, configuredEmailHash) &&
            CryptographicOperations.FixedTimeEquals(providedPasswordHash, configuredPasswordHash);
    }
}
