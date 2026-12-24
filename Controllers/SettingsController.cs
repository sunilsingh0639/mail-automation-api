using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Entities;
using mail_automation.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers;

[ApiController]
[Authorize]
[Route("api/settings")]
public class SettingsController(
    CareerMailerDbContext db,
    ICurrentUserService current) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var settings = await db.UserSettings.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        var smtp = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        var user = await current.GetAuthenticatedUserAsync(db);
        return Ok(new ApiResponse<object>(true, "Settings loaded", new
        {
            senderDisplayName = settings?.SenderDisplayName ?? "",
            senderEmail = smtp?.IsConfigured == true ? smtp.SenderEmail : null,
            defaultMailTemplateId = settings?.DefaultMailTemplateId,
            defaultResumeId = settings?.DefaultResumeId,
            emailSignature = settings?.EmailSignature ?? "",
            duplicateEmailProtection = settings?.DuplicateEmailProtection ?? true,
            emailConfirmationPreferences = settings?.EmailConfirmationPreferences ?? true
        }));
    }

    [HttpPut]
    public async Task<IActionResult> Update([FromBody] SettingsRequest request)
    {
        if (await current.GetAuthenticatedUserAsync(db) == null)
            return Unauthorized(new ApiResponse<object>(false, "Authenticated user record not found", null));
        var settings = await db.UserSettings.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        if (settings == null)
        {
            settings = new UserSettings { UserId = current.UserId };
            db.UserSettings.Add(settings);
        }
        settings.SenderDisplayName = request.SenderDisplayName;
        settings.DefaultMailTemplateId = request.DefaultMailTemplateId;
        settings.DefaultResumeId = request.DefaultResumeId;
        settings.EmailSignature = request.EmailSignature;
        settings.DuplicateEmailProtection = request.DuplicateEmailProtection;
        settings.EmailConfirmationPreferences = request.EmailConfirmationPreferences;
        settings.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Settings saved", settings));
    }
}
