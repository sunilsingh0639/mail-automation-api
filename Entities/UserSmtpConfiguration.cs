namespace mail_automation.Entities;

public class UserSmtpConfiguration
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string SenderEmail { get; set; } = "";
    public string SenderDisplayName { get; set; } = "";
    public string AppPasswordEncrypted { get; set; } = "";
    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 465;
    public string SecurityType { get; set; } = "SSL/TLS";
    public bool IsConfigured { get; set; }
    public bool RequiresReauthentication { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTime? LastTestedAt { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}
