namespace mail_automation.Services;

public interface IEmailMessageSender
{
    Task<string> SendAsync(byte[] mimeMessage, CancellationToken cancellationToken = default);
    Task<string> SendAsync(byte[] mimeMessage, SmtpSettings settings, CancellationToken cancellationToken = default);
}

public enum SmtpSendFailureKind
{
    Rejected,
    Authentication,
    Configuration,
    Quota,
    Unavailable,
    Unknown
}

public sealed class SmtpSendException(SmtpSendFailureKind kind, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public SmtpSendFailureKind Kind { get; } = kind;
}
