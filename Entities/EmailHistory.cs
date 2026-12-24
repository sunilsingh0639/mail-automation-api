namespace mail_automation.Entities;

public class EmailHistory
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string BatchId { get; set; } = Guid.NewGuid().ToString();
    public string SenderEmail { get; set; } = "";
    public string RecipientEmail { get; set; } = "";
    public string Subject { get; set; } = "";
    public string? Body { get; set; }
    public int? MailTemplateId { get; set; }
    public int? ResumeId { get; set; }
    public string? ResumeFileName { get; set; }
    public int ResumeVersion { get; set; }
    public string? GmailMessageId { get; set; }
    public string SubmissionStatus { get; set; } = "Pending";
    public string? ErrorMessage { get; set; }
    public DateTime? SentDate { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public User? User { get; set; }
}
