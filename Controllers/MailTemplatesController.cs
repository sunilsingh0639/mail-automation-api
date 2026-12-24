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
[Route("api/mail-templates")]
public class MailTemplatesController(CareerMailerDbContext db, ICurrentUserService current) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll() => Ok(new ApiResponse<object>(true, "Templates loaded", await db.MailTemplates
        .Where(x => x.UserId == current.UserId && x.IsActive)
        .OrderByDescending(x => x.UpdatedDate).ToListAsync()));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var item = await db.MailTemplates.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        return item == null ? NotFound(new ApiResponse<object>(false, "Template not found", null)) : Ok(new ApiResponse<object>(true, "Template loaded", item));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] MailTemplateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TemplateName) || string.IsNullOrWhiteSpace(request.EmailSubject))
            return BadRequest(new ApiResponse<object>(false, "Template name and subject are required", null));
        if (await db.MailTemplates.AnyAsync(x => x.UserId == current.UserId && x.TemplateName == request.TemplateName))
            return Conflict(new ApiResponse<object>(false, "A template with this name already exists", null));
        if (await current.GetAuthenticatedUserAsync(db) == null)
            return Unauthorized(new ApiResponse<object>(false, "Authenticated user record not found", null));
        if (request.IsDefault) await ClearDefaultAsync();
        var item = new MailTemplate { UserId = current.UserId, TemplateName = request.TemplateName.Trim(), EmailSubject = request.EmailSubject.Trim(), EmailBodyHtml = request.EmailBodyHtml, EmailBodyPlainText = request.EmailBodyPlainText, IsDefault = request.IsDefault };
        db.MailTemplates.Add(item);
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Template created", item));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] MailTemplateRequest request)
    {
        var item = await db.MailTemplates.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "Template not found", null));
        if (await db.MailTemplates.AnyAsync(x => x.UserId == current.UserId && x.Id != id && x.TemplateName == request.TemplateName))
            return Conflict(new ApiResponse<object>(false, "A template with this name already exists", null));
        if (request.IsDefault) await ClearDefaultAsync();
        item.TemplateName = request.TemplateName.Trim();
        item.EmailSubject = request.EmailSubject.Trim();
        item.EmailBodyHtml = request.EmailBodyHtml;
        item.EmailBodyPlainText = request.EmailBodyPlainText;
        item.IsDefault = request.IsDefault;
        item.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Template updated", item));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var item = await db.MailTemplates.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "Template not found", null));
        item.IsActive = false;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Template deleted", null));
    }

    [HttpPut("{id:int}/set-default")]
    public async Task<IActionResult> SetDefault(int id)
    {
        var item = await db.MailTemplates.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "Template not found", null));
        await ClearDefaultAsync();
        item.IsDefault = true;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Default template updated", item));
    }

    private async Task ClearDefaultAsync()
    {
        var defaults = await db.MailTemplates.Where(x => x.UserId == current.UserId && x.IsDefault).ToListAsync();
        foreach (var item in defaults) item.IsDefault = false;
    }
}
