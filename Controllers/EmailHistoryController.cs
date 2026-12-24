using System.Text;
using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers;

[ApiController]
[Authorize]
[Route("api/email-history")]
public class EmailHistoryController(CareerMailerDbContext db, ICurrentUserService current) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 15, [FromQuery] string? search = null, [FromQuery] string? status = null, [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.EmailHistory.Where(x => x.UserId == current.UserId);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.RecipientEmail.Contains(search) || x.Subject.Contains(search));
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
            query = query.Where(x => x.SubmissionStatus.ToLower() == status.ToLower());
        if (from.HasValue) query = query.Where(x => x.CreatedDate >= from.Value);
        if (to.HasValue) query = query.Where(x => x.CreatedDate <= to.Value);
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.CreatedDate).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return Ok(new { success = true, data = items, page, pageSize, total, totalPages = (int)Math.Ceiling(total / (double)pageSize) });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var item = await db.EmailHistory.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        return item == null ? NotFound(new ApiResponse<object>(false, "History item not found", null)) : Ok(new ApiResponse<object>(true, "History item loaded", item));
    }

    [HttpGet("statistics")]
    public async Task<IActionResult> Statistics()
    {
        var history = db.EmailHistory.Where(x => x.UserId == current.UserId);
        var result = await history.GroupBy(x => x.SubmissionStatus).Select(x => new { status = x.Key, count = x.Count() }).ToListAsync();
        return Ok(new ApiResponse<object>(true, "Statistics loaded", result));
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] string? search = null, [FromQuery] string? status = null)
    {
        var query = db.EmailHistory.Where(x => x.UserId == current.UserId);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.RecipientEmail.Contains(search) || x.Subject.Contains(search));
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
            query = query.Where(x => x.SubmissionStatus.ToLower() == status.ToLower());
        var rows = await query.OrderByDescending(x => x.CreatedDate).ToListAsync();
        var csv = new StringBuilder("Recipient,Subject,Status,GmailMessageId,SentDate,Error\r\n");
        foreach (var row in rows)
            csv.AppendLine($"{Csv(row.RecipientEmail)},{Csv(row.Subject)},{Csv(row.SubmissionStatus)},{Csv(row.GmailMessageId)},{Csv(row.SentDate?.ToString("O"))},{Csv(row.ErrorMessage)}");
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", "careermailer-history.csv");
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var item = await db.EmailHistory.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "History item not found", null));
        db.EmailHistory.Remove(item);
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "History item deleted", null));
    }

    private static string Csv(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
}
