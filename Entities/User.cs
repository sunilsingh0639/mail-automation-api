namespace mail_automation.Entities;

public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string? GoogleSubject { get; set; }
    public string DisplayName { get; set; } = "";
    public string? PictureUrl { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}
