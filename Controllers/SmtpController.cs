using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Entities;
using mail_automation.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers;

[ApiController]
[Authorize]
[Route("api/smtp")]
public class SmtpController(
    CareerMailerDbContext db,
    ICurrentUserService current,
    IDataProtectionProvider dataProtectionProvider,
    ILogger<SmtpController> logger) : ControllerBase
{
    private const string ProtectorPurpose = "CareerMailer.UserSmtp.AppPassword.v1";

    [HttpGet("status")]
    public async Task<IActionResult> Status()
    {
        var status = await GetStatusAsync();
        return Ok(new ApiResponse<object>(true, "SMTP status loaded", status));
    }

    [HttpGet("configuration")]
    public async Task<IActionResult> Configuration()
    {
        var status = await GetStatusAsync();
        return Ok(new ApiResponse<object>(true, "SMTP configuration loaded", status));
    }

    [HttpPost("test-connection")]
    [EnableRateLimiting("smtp")]
    public async Task<IActionResult> TestConnection([FromBody] SmtpConfigurationRequest? request)
    {
        var user = await current.GetAuthenticatedUserAsync(db);
        if (user == null)
            return Unauthorized(new ApiResponse<object>(false, "Authenticated user record not found", null));

        var existing = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        var senderEmail = string.IsNullOrWhiteSpace(request?.SenderEmail)
            ? existing?.SenderEmail
            : request.SenderEmail;
        var appPassword = request?.AppPassword?.Trim().Replace(" ", "").Replace("-", "");

        if (request != null)
        {
            senderEmail = user.Email;
            if (!ValidateAppPassword(appPassword))
                return BadRequest(new ApiResponse<object>(false, "Enter a valid 16-character Gmail App Password.", null));
        }
        else if (existing == null || !existing.IsConfigured)
        {
            return StatusCode(StatusCodes.Status400BadRequest,
                new ApiResponse<object>(false, "SMTP_NOT_CONFIGURED", null));
        }
        else
        {
            appPassword = Decrypt(existing.AppPasswordEncrypted);
        }

        senderEmail = senderEmail?.Trim();
        if (!string.Equals(senderEmail, user.Email, StringComparison.OrdinalIgnoreCase))
            return BadRequest(new ApiResponse<object>(false, "The sender email must match your registered account email.", null));

        var result = await VerifyGmailAsync(senderEmail!, appPassword!);
        if (!result.Success)
        {
            if (existing != null && result.Message.Contains("authentication", StringComparison.OrdinalIgnoreCase))
            {
                existing.RequiresReauthentication = true;
                existing.IsConfigured = false;
                existing.UpdatedDate = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
            return StatusCode(result.StatusCode, new ApiResponse<object>(false, result.Message, null));
        }

        if (existing != null)
        {
            existing.LastTestedAt = DateTime.UtcNow;
            existing.UpdatedDate = DateTime.UtcNow;
            existing.RequiresReauthentication = false;
            await db.SaveChangesAsync();
        }

        return Ok(new ApiResponse<object>(true, "Gmail SMTP connection verified.", await GetStatusAsync()));
    }

    [HttpPut("configuration")]
    [EnableRateLimiting("smtp")]
    public async Task<IActionResult> Save([FromBody] SmtpConfigurationRequest request)
    {
        var user = await current.GetAuthenticatedUserAsync(db);
        if (user == null)
            return Unauthorized(new ApiResponse<object>(false, "Authenticated user record not found", null));

        var appPassword = request.AppPassword?.Trim().Replace(" ", "").Replace("-", "");
        if (!ValidateAppPassword(appPassword))
            return BadRequest(new ApiResponse<object>(false, "Enter a valid 16-character Gmail App Password.", null));
        if (!string.Equals(user.Email, current.Email, StringComparison.OrdinalIgnoreCase))
            return Unauthorized(new ApiResponse<object>(false, "Authenticated user mismatch", null));

        var verification = await VerifyGmailAsync(user.Email, appPassword!);
        if (!verification.Success)
            return StatusCode(verification.StatusCode, new ApiResponse<object>(false, verification.Message, null));

        var configuration = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        if (configuration == null)
        {
            configuration = new UserSmtpConfiguration { UserId = current.UserId };
            db.UserSmtpConfigurations.Add(configuration);
        }

        var displayName = string.IsNullOrWhiteSpace(request.SenderDisplayName)
            ? (await db.UserSettings.FirstOrDefaultAsync(x => x.UserId == current.UserId))?.SenderDisplayName
            : request.SenderDisplayName.Trim();
        displayName = string.IsNullOrWhiteSpace(displayName) ? user.DisplayName : displayName.Trim();

        configuration.SenderEmail = user.Email.Trim();
        configuration.SenderDisplayName = displayName;
        configuration.AppPasswordEncrypted = Encrypt(appPassword!);
        configuration.Host = "smtp.gmail.com";
        configuration.Port = 465;
        configuration.SecurityType = "SSL/TLS";
        configuration.IsConfigured = true;
        configuration.RequiresReauthentication = false;
        configuration.IsEnabled = true;
        configuration.LastTestedAt = DateTime.UtcNow;
        configuration.UpdatedDate = DateTime.UtcNow;

        var settings = await db.UserSettings.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        if (settings == null)
        {
            settings = new UserSettings { UserId = current.UserId };
            db.UserSettings.Add(settings);
        }
        settings.SenderDisplayName = displayName;
        settings.UpdatedDate = DateTime.UtcNow;

        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Gmail SMTP account connected successfully.", await GetStatusAsync()));
    }

    [HttpDelete("configuration")]
    public async Task<IActionResult> Disconnect()
    {
        var configuration = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        if (configuration != null)
        {
            configuration.AppPasswordEncrypted = "";
            configuration.IsConfigured = false;
            configuration.RequiresReauthentication = false;
            configuration.IsEnabled = false;
            configuration.UpdatedDate = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        return Ok(new ApiResponse<object>(true, "Gmail SMTP disconnected.", await GetStatusAsync()));
    }

    private async Task<object> GetStatusAsync()
    {
        var user = await current.GetAuthenticatedUserAsync(db);
        var configuration = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        var settings = await db.UserSettings.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        var senderEmail = configuration?.SenderEmail;
        if (string.IsNullOrWhiteSpace(senderEmail)) senderEmail = user?.Email;

        return new
        {
            isConfigured = configuration?.IsConfigured == true,
            requiresReauthentication = configuration?.RequiresReauthentication == true,
            senderEmail,
            senderDisplayName = configuration?.SenderDisplayName
                ?? settings?.SenderDisplayName
                ?? user?.DisplayName
                ?? "",
            host = configuration?.Host ?? "smtp.gmail.com",
            port = configuration?.Port ?? 465,
            securityType = configuration?.SecurityType ?? "SSL/TLS",
            lastTestedAt = configuration?.LastTestedAt,
            updatedAt = configuration?.UpdatedDate
        };
    }

    private async Task<(bool Success, int StatusCode, string Message)> VerifyGmailAsync(string senderEmail, string appPassword)
    {
        try
        {
            using var client = new SmtpClient();
            client.Timeout = 60000;
            await client.ConnectAsync("smtp.gmail.com", 465, SecureSocketOptions.SslOnConnect, HttpContext.RequestAborted);
            await client.AuthenticateAsync(senderEmail, appPassword, HttpContext.RequestAborted);
            await client.DisconnectAsync(true, HttpContext.RequestAborted);
            return (true, StatusCodes.Status200OK, "Gmail SMTP connection verified.");
        }
        catch (AuthenticationException)
        {
            logger.LogWarning("Gmail SMTP authentication failed for user {UserId}.", current.UserId);
            return (false, StatusCodes.Status401Unauthorized,
                "Gmail authentication failed. Check the 16-character App Password and ensure 2-Step Verification is enabled.");
        }
        catch (Exception exception) when (exception is IOException or SocketException or SmtpProtocolException or TimeoutException)
        {
            logger.LogWarning(exception, "Gmail SMTP network test failed for user {UserId}.", current.UserId);
            return (false, StatusCodes.Status503ServiceUnavailable,
                "Gmail SMTP is temporarily unreachable. Check your network or try again shortly.");
        }
        catch (Exception exception) when (exception is MailKit.Security.SslHandshakeException)
        {
            logger.LogWarning(exception, "Gmail SMTP TLS test failed for user {UserId}.", current.UserId);
            return (false, StatusCodes.Status503ServiceUnavailable,
                "A secure connection to Gmail SMTP could not be established.");
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Gmail SMTP test failed for user {UserId}.", current.UserId);
            return (false, StatusCodes.Status503ServiceUnavailable,
                "Gmail SMTP could not be verified. Please try again.");
        }
    }

    private static bool ValidateAppPassword(string? appPassword)
    {
        return !string.IsNullOrWhiteSpace(appPassword) &&
            appPassword.Length == 16 &&
            appPassword.All(char.IsLetterOrDigit);
    }

    private string Encrypt(string value)
    {
        var protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        return protector.Protect(value);
    }

    private string Decrypt(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        return protector.Unprotect(value);
    }
}
