namespace mail_automation.Entities.JobAutomation;

public class AutomationSettings
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public bool IsEnabled { get; set; } = false;
    public bool SetupCompleted { get; set; } = false;
    public string ScheduleCron { get; set; } = "0 9 * * *";  // Daily 9 AM
    public int MaxDailyApplications { get; set; } = 10;
    public bool RequireApprovalBeforeSend { get; set; } = true;
    public string? NotificationEmail { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}
