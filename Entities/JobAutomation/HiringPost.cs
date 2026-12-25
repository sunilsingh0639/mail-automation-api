namespace mail_automation.Entities.JobAutomation;

public class HiringPost
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Title { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string? Location { get; set; }
    public string? JobType { get; set; }
    public string? Description { get; set; }
    public string? ContactEmail { get; set; }
    public string? SourceUrl { get; set; }
    public string Source { get; set; } = "Manual";   // Manual | OCR | CSV | URL
    public string Status { get; set; } = "New";      // New | Reviewed | Applied | Ignored
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}
