namespace mail_automation.Services.JobAutomation;

public record DiscoveredProviderJob(
    string? ExternalJobId,
    string Title,
    string CompanyName,
    string? Location,
    string? JobType,
    string? Description,
    string? SourceUrl,
    DateTime? PublishedDate,
    string? CompanyLogo = null,
    string? City = null,
    string? Country = null,
    string? Publisher = null,
    bool? IsRemote = null);

public record JobSearchCriteria(
    IReadOnlyList<string> JobTitles,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> Locations,
    IReadOnlyList<string> ExcludeKeywords,
    IReadOnlyList<string> JobTypes,
    decimal MinExperienceYears,
    decimal MaxExperienceYears,
    string CountryCode,
    IReadOnlyList<string>? BoardIdentifiers = null,
    string? ProviderApiKey = null,
    string? ProviderHost = null);

public interface IJobDiscoveryProvider
{
    string ProviderKey { get; }
    Task<IReadOnlyList<DiscoveredProviderJob>> DiscoverAsync(
        JobSearchCriteria criteria,
        CancellationToken ct = default);
}
