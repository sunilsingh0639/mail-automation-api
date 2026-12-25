namespace mail_automation.Entities;

public class ActivityLog
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Action { get; set; } = "";
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public User? User { get; set; }
}
