namespace mail_automation.Entities;

public class GoogleAccount
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Email { get; set; } = "";
    public string? AccessTokenEncrypted { get; set; }
    public string? RefreshTokenEncrypted { get; set; }
    public DateTime? AccessTokenExpiresAt { get; set; }
    public string? Scope { get; set; }
    public bool IsConnected { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
    public User? User { get; set; }
}
