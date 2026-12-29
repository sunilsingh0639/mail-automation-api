namespace mail_automation.DTOs.JobAutomation;

// ── Preferences ──────────────────────────────────────────────────────────────
public record JobPreferenceDto(
    int Id,
    List<string> JobTitles,
    List<string> Locations,
    List<string> Keywords,
    List<string> ExcludeKeywords,
    List<string> JobTypes,
    decimal MinExperienceYears,
    decimal MaxExperienceYears,
    string CountryCode,
    bool AutoApplyEnabled,
    int DailyApplicationLimit);

public record SaveJobPreferenceRequest(
    List<string> JobTitles,
    List<string> Locations,
    List<string> Keywords,
    List<string> ExcludeKeywords,
    List<string> JobTypes,
    decimal MinExperienceYears,
    decimal MaxExperienceYears,
    bool AutoApplyEnabled,
    int DailyApplicationLimit,
    string CountryCode = "in");

// ── Hiring Posts ──────────────────────────────────────────────────────────────
public record HiringPostDto(
    int Id,
    string Title,
    string CompanyName,
    string? Location,
    string? JobType,
    string? Description,
    string? ContactEmail,
    string? SourceUrl,
    string Source,
    string Status,
    DateTime CreatedDate);

public record CreateHiringPostRequest(
    string Title,
    string CompanyName,
    string? Location,
    string? JobType,
    string? Description,
    string? ContactEmail,
    string? SourceUrl,
    string Source = "Manual");

public record UpdateHiringPostStatusRequest(string Status);

// ── Discovered Jobs ───────────────────────────────────────────────────────────
public record DiscoveredJobDto(
    int Id,
    int? HiringPostId,
    string Title,
    string CompanyName,
    string? Location,
    string? JobType,
    string? Description,
    string? ContactEmail,
    string? SourceUrl,
    string? SourceProvider,
    string? ExternalJobId,
    string? CompanyLogo,
    string? City,
    string? Country,
    string? Publisher,
    bool? IsRemote,
    DateTime? PublishedDate,
    int MatchScore,
    List<string> MatchReasons,
    string Status,
    DateTime CreatedDate);

public record UpdateDiscoveredJobStatusRequest(string Status);

// ── Applications ──────────────────────────────────────────────────────────────
public record JobApplicationDto(
    int Id,
    int DiscoveredJobId,
    string RecipientEmail,
    string CompanyName,
    string JobTitle,
    string Subject,
    string Status,
    string? MessageId,
    string? ErrorMessage,
    string TriggerType,
    DateTime CreatedDate,
    DateTime? SentDate);

public record SendJobApplicationRequest(
    int DiscoveredJobId,
    int? TemplateId,
    int? ResumeId,
    string? CustomSubject);

// ── Automation Settings ───────────────────────────────────────────────────────
public record AutomationSettingsDto(
    bool IsEnabled,
    bool SetupCompleted,
    string ScheduleCron,
    int MaxDailyApplications,
    bool RequireApprovalBeforeSend,
    string? NotificationEmail);

public record SaveAutomationSettingsRequest(
    bool IsEnabled,
    string ScheduleCron,
    int MaxDailyApplications,
    bool RequireApprovalBeforeSend,
    string? NotificationEmail);

// ── Logs ──────────────────────────────────────────────────────────────────────
public record AutomationLogDto(
    int Id,
    string Event,
    string Level,
    string Message,
    string? Details,
    string? JobTitle,
    string? CompanyName,
    string? HangfireJobId,
    DateTime CreatedDate);

// ── Dashboard ─────────────────────────────────────────────────────────────────
public record AutomationDashboardDto(
    bool IsEnabled,
    bool SetupCompleted,
    int TotalHiringPosts,
    int TotalDiscoveredJobs,
    int PendingApprovals,
    int TotalApplications,
    int SentApplications,
    int FailedApplications,
    int TodayApplications,
    List<HiringPostDto> RecentHiringPosts,
    List<DiscoveredJobDto> RecentDiscoveredJobs,
    List<JobApplicationDto> RecentApplications);

// ── Pagination ────────────────────────────────────────────────────────────────
public record PagedResult<T>(List<T> Items, int Total, int Page, int PageSize);

// ── Job Matching ──────────────────────────────────────────────────────────────
public record RunMatchingRequest(int? HiringPostId);
public record RunMatchingResult(int JobsMatched, int NewDiscoveries);
public record FetchUrlRequest(string Url);
public record ProviderCapabilityDto(
    string Key,
    string Name,
    string CapabilityStatus,
    string AuthenticationMethod,
    bool JobDiscovery,
    bool HiringPostDiscovery,
    bool DirectApplication,
    bool AssistedApplication,
    bool Connected,
    string? AccountLabel,
    string? ErrorMessage,
    DateTime? LastSyncDate,
    bool ProfileAuthorized = false,
    bool JobDiscoveryEnabled = false,
    bool ApplicationSubmissionAuthorized = false,
    bool AccountConnected = false);
public record ProviderConnectionRequest(string? AccountLabel);
public record JSearchProviderConfigurationRequest(string? RapidApiKey, string? RapidApiHost);
//public record FetchUrlRequest(string Url);

// ── Admin ─────────────────────────────────────────────────────────────────────
public record AdminAutomationUserSummary(
    int UserId,
    string UserEmail,
    string UserFullName,
    bool AutomationEnabled,
    int TotalHiringPosts,
    int TotalDiscoveredJobs,
    int TotalApplications,
    int SentApplications,
    DateTime? LastActivityDate);
