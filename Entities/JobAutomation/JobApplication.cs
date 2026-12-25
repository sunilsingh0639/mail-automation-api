namespace mail_automation.Entities.JobAutomation;

public class JobApplication
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int DiscoveredJobId { get; set; }
    public string RecipientEmail { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string JobTitle { get; set; } = "";
    public string Subject { get; set; } = "";
    public int? TemplateId { get; set; }
    public int? ResumeId { get; set; }
    public string Status { get; set; } = "Pending";  // Pending | Sent | Failed | Cancelled
    public string? MessageId { get; set; }
    public string? ErrorMessage { get; set; }
    public string TriggerType { get; set; } = "Manual"; // Manual | Scheduled
    public bool IsDuplicate { get; set; } = false;
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? SentDate { get; set; }
}
