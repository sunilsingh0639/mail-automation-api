namespace mail_automation.Entities.JobAutomation;

public class JobPreference
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string JobTitles { get; set; } = "[]";
    public string Locations { get; set; } = "[]";
    public string Keywords { get; set; } = "[]";
    public string ExcludeKeywords { get; set; } = "[]";
    public string JobTypes { get; set; } = "[]";
    public string CountryCode { get; set; } = "in";
    public decimal MinExperienceYears { get; set; } = 0;
    public decimal MaxExperienceYears { get; set; } = 10;
    public bool AutoApplyEnabled { get; set; } = false;
    public int DailyApplicationLimit { get; set; } = 10;
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedDate { get; set; } = DateTime.UtcNow;
}
