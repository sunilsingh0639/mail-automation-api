namespace mail_automation.Entities.JobAutomation;

public class ProviderSyncLog
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string ProviderKey { get; set; } = "";
    public string Status { get; set; } = "Running";
    public int JobsDiscovered { get; set; }
    public int HiringPostsDiscovered { get; set; }
    public int DuplicateRecordsSkipped { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime StartedDate { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedDate { get; set; }
}
