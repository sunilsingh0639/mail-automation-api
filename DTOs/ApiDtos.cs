namespace mail_automation.DTOs;

public record ApiResponse<T>(bool Success, string Message, T? Data, List<string>? Errors = null);

public record MailTemplateRequest(string TemplateName, string EmailSubject, string EmailBodyHtml, string EmailBodyPlainText, bool IsDefault = false);
public record ResumeMetadataRequest(string ResumeName, bool IsDefault);
public record SendMailRequest(List<string>? Recipients, int? TemplateId, int? ResumeId, string? Subject, string? BodyHtml, string? BodyText);
public record LoginRequest(string? Email, string? Password);
public record SettingsRequest(string SenderDisplayName, int? DefaultMailTemplateId, int? DefaultResumeId, string EmailSignature, bool DuplicateEmailProtection, bool EmailConfirmationPreferences);

public record SmtpConfigurationRequest(
    string? SenderEmail,
    string? SenderDisplayName,
    string AppPassword,
    string? Host,
    int? Port,
    string? SecurityType);
