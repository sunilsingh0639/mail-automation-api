namespace mail_automation.Entities;

public class MailTemplate
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string TemplateName { get; set; } = "";
    public string EmailSubject { get; set; } = "";
    public string EmailBodyHtml { get; set; } = "";
    public string EmailBodyPlainText { get; set; } = "";
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
    public User? User { get; set; }
}
