namespace mail_automation.Entities;

public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? MobileNumber { get; set; }
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "User";
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; } = false;
    public bool MustChangePassword { get; set; } = false;
    public int? CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
    public bool SmartJobAutomationEnabled { get; set; } = false;

    // Legacy compat - maps to FullName
    public string DisplayName
    {
        get => FullName;
        set => FullName = value;
    }
    public string? PictureUrl { get; set; }
}
