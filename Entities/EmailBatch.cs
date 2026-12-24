namespace mail_automation.Entities;

public class EmailBatch
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string BatchId { get; set; } = Guid.NewGuid().ToString();
    public int TotalRecipients { get; set; }
    public int SentCount { get; set; }
    public int FailedCount { get; set; }
    public int UnknownCount { get; set; }
    public int PendingCount { get; set; }
    public string? IdempotencyKey { get; set; }
    public string? RequestHash { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedDate { get; set; }
}
