namespace mail_automation.Services;

public interface IEmailMessageSender
{
    Task<string> SendAsync(string accessToken, byte[] mimeMessage, CancellationToken cancellationToken = default);
}

public enum GmailSendFailureKind
{
    Rejected,
    Authorization,
    Quota,
    Unknown
}

public sealed class GmailSendException(GmailSendFailureKind kind, string message) : Exception(message)
{
    public GmailSendFailureKind Kind { get; } = kind;
}

public interface IGmailSmtpTransport : IDisposable
{
    bool IsConnected { get; }
    Task ConnectAsync(string host, int port, MailKit.Security.SecureSocketOptions options, CancellationToken cancellationToken);
    Task AuthenticateAsync(MailKit.Security.SaslMechanism mechanism, CancellationToken cancellationToken);
    Task SendAsync(MimeKit.MimeMessage message, CancellationToken cancellationToken);
    Task DisconnectAsync(bool quit, CancellationToken cancellationToken);
}
