namespace mail_automation.Entities.JobAutomation;

public class DiscoveredJob
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int? HiringPostId { get; set; }
    public string Title { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string? Location { get; set; }
    public string? JobType { get; set; }
    public string? Description { get; set; }
    public string? ContactEmail { get; set; }
    public string? SourceUrl { get; set; }
    public string? SourceProvider { get; set; }
    public string? ExternalJobId { get; set; }
    public string? CompanyLogo { get; set; }
    public string? City { get; set; }
    public string? Country { get; set; }
    public string? Publisher { get; set; }
    public bool? IsRemote { get; set; }
    public DateTime? PublishedDate { get; set; }
    public int MatchScore { get; set; } = 0;          // 0-100
    public string MatchReasons { get; set; } = "[]";  // JSON array of matched keywords/titles
    public string Status { get; set; } = "Pending";   // Pending | Approved | Rejected | Applied
    public string? JobFingerprint { get; set; }        // SHA256 of CompanyName+Title+Location for dedup
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}
