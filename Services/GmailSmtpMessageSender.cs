using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace mail_automation.Services;

public sealed class GmailSmtpMessageSender(Func<IGmailSmtpTransport>? transportFactory = null) : IEmailMessageSender
{
    public async Task<string> SendAsync(string accessToken, byte[] mimeMessage, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream(mimeMessage);
        var message = await MimeMessage.LoadAsync(stream, cancellationToken);
        var senderEmail = message.From.Mailboxes.FirstOrDefault()?.Address;
        if (string.IsNullOrWhiteSpace(senderEmail))
            throw new InvalidDataException("MIME message is missing a sender address.");
        if (string.IsNullOrWhiteSpace(message.MessageId))
            message.MessageId = $"{Guid.NewGuid():N}@{senderEmail[(senderEmail.LastIndexOf('@') + 1)..]}";

        using var smtp = (transportFactory ?? (() => new MailKitSmtpTransport()))();
        try
        {
            await smtp.ConnectAsync("smtp.gmail.com", 587, SecureSocketOptions.StartTls, cancellationToken);
            //await smtp.AuthenticateAsync(new SaslMechanismOAuth2(senderEmail, accessToken), cancellationToken);
            await smtp.AuthenticateAsync(new SaslMechanismOAuth2("sunilsingh15072002@gmail.com", "Jaipur@201301"), cancellationToken);
            await smtp.SendAsync(message, cancellationToken);
            return message.MessageId;
        }
        catch (AuthenticationException)
        {
            throw new GmailSendException(GmailSendFailureKind.Authorization, "Gmail SMTP authorization failed. Reconnect the Google account and approve the required mail access.");
        }
        catch (SmtpCommandException exception)
        {
            var quotaFailure = exception.StatusCode == SmtpStatusCode.ExceededStorageAllocation ||
                exception.Message.Contains("quota", StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains("daily limit", StringComparison.OrdinalIgnoreCase);
            throw new GmailSendException(
                quotaFailure ? GmailSendFailureKind.Quota : GmailSendFailureKind.Rejected,
                quotaFailure
                    ? "Gmail SMTP rejected the request because of a quota or sending limit."
                    : "Gmail SMTP rejected the message.");
        }
        finally
        {
            if (smtp.IsConnected)
            {
                try
                {
                    await smtp.DisconnectAsync(true, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    System.Diagnostics.Trace.TraceWarning("SMTP disconnect failed after submission: {0}", exception.GetType().Name);
                }
            }
        }
    }

    private sealed class MailKitSmtpTransport : IGmailSmtpTransport
    {
        private readonly SmtpClient client = new();
        public bool IsConnected => client.IsConnected;

        public Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken cancellationToken) =>
            client.ConnectAsync(host, port, options, cancellationToken);

        public Task AuthenticateAsync(SaslMechanism mechanism, CancellationToken cancellationToken) =>
            client.AuthenticateAsync(mechanism, cancellationToken);

        public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken) =>
            _ = await client.SendAsync(FormatOptions.Default, new SmtpSendRequest(message), cancellationToken);

        public Task DisconnectAsync(bool quit, CancellationToken cancellationToken) =>
            client.DisconnectAsync(quit, cancellationToken);

        public void Dispose() => client.Dispose();
    }
}
