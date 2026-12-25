namespace mail_automation.Entities.JobAutomation;

public class AutomationLog
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Event { get; set; } = "";       // JobDiscovered | ApplicationSent | MatchRun | Error
    public string Level { get; set; } = "Info";   // Info | Warning | Error
    public string Message { get; set; } = "";
    public string? Details { get; set; }
    public string? JobTitle { get; set; }
    public string? CompanyName { get; set; }
    public string? HangfireJobId { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}
