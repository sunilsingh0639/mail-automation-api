using mail_automation.Data;
using mail_automation.Entities;

namespace mail_automation.Services;

public interface IActivityLogService
{
    Task LogAsync(int userId, string action, string? details = null, string? ipAddress = null);
}

public class ActivityLogService(CareerMailerDbContext db) : IActivityLogService
{
    public async Task LogAsync(int userId, string action, string? details = null, string? ipAddress = null)
    {
        db.ActivityLogs.Add(new ActivityLog
        {
            UserId = userId,
            Action = action,
            Details = details,
            IpAddress = ipAddress,
            CreatedDate = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }
}
