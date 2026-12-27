namespace mail_automation.Entities.JobAutomation;

public class JobSourceConnection
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string ProviderKey { get; set; } = "";
    public string Status { get; set; } = "Disconnected";
    public string AuthenticationMethod { get; set; } = "None";
    public string? AccountLabel { get; set; }
    public string? ErrorMessage { get; set; }
    public string? EncryptedConfiguration { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTime? LastSyncDate { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}
