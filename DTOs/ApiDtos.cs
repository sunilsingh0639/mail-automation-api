namespace mail_automation.DTOs;

public record ApiResponse<T>(bool Success, string Message, T? Data, List<string>? Errors = null);

public record MailTemplateRequest(string TemplateName, string EmailSubject, string EmailBodyHtml, string EmailBodyPlainText, bool IsDefault = false);
public record ResumeMetadataRequest(string ResumeName, bool IsDefault);
public record SendMailRequest(List<string>? Recipients, int? TemplateId, int? ResumeId, string? Subject, string? BodyHtml, string? BodyText);
public record LoginRequest(string? Email, string? Password);
public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword, string? ConfirmPassword);
public record SettingsRequest(string SenderDisplayName, int? DefaultMailTemplateId, int? DefaultResumeId, string EmailSignature, bool DuplicateEmailProtection, bool EmailConfirmationPreferences);

public record SmtpConfigurationRequest(
    string? SenderEmail,
    string? SenderDisplayName,
    string AppPassword,
    string? Host,
    int? Port,
    string? SecurityType);

// Admin DTOs
public record CreateUserRequest(
    string FullName,
    string Email,
    string Password,
    string ConfirmPassword,
    string? MobileNumber,
    bool IsActive = true,
    bool SmartJobAutomationEnabled = false);

public record UpdateUserRequest(
    string FullName,
    string? MobileNumber,
    bool IsActive,
    bool SmartJobAutomationEnabled = false);

public record ResetUserPasswordRequest(
    string NewPassword,
    string ConfirmPassword);

public record AdminUserListItem(
    int Id,
    string FullName,
    string Email,
    string? MobileNumber,
    bool IsActive,
    bool SmartJobAutomationEnabled,
    string SmtpStatus,
    bool HasResume,
    int TotalEmails,
    int SuccessfulEmails,
    int FailedEmails,
    DateTime CreatedDate,
    DateTime? LastLoginAt);

public record AdminUserDetail(
    int Id,
    string FullName,
    string Email,
    string? MobileNumber,
    bool IsActive,
    bool SmartJobAutomationEnabled,
    bool MustChangePassword,
    string SmtpStatus,
    bool HasResume,
    int TotalEmails,
    int SuccessfulEmails,
    int FailedEmails,
    int PendingEmails,
    DateTime CreatedDate,
    DateTime? LastLoginAt,
    int? CreatedBy);
