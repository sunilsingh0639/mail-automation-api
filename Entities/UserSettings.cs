namespace mail_automation.Entities;

public class UserSettings
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string SenderDisplayName { get; set; } = "";
    public int? DefaultMailTemplateId { get; set; }
    public int? DefaultResumeId { get; set; }
    public string EmailSignature { get; set; } = "";
    public bool DuplicateEmailProtection { get; set; } = true;
    public bool EmailConfirmationPreferences { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}
