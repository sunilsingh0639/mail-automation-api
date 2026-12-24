
using System.IO;
using System.Net;
using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace mail_automation.Services;

public sealed class SmtpEmailSender(
    IOptions<SmtpSettings> options,
    ILogger<SmtpEmailSender> logger) : IEmailMessageSender
{
    public async Task<string> SendAsync(
        byte[] mimeMessage,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.Value.AppPassword))
            throw new SmtpSendException(SmtpSendFailureKind.Configuration, "SMTP sender settings are not configured.");
        return await SendAsync(mimeMessage, options.Value, cancellationToken);
    }

    public async Task<string> SendAsync(
        byte[] mimeMessage,
        SmtpSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settings.SenderEmail) ||
            string.IsNullOrWhiteSpace(settings.AppPassword))
        {
            throw new SmtpSendException(
                SmtpSendFailureKind.Configuration,
                "SMTP sender settings are not configured.");
        }

        var senderEmail = settings.SenderEmail.Trim();

        var appPassword = settings.AppPassword
            .Trim()
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        var host = settings.Host.Trim();
        var port = settings.Port;

        if (string.IsNullOrWhiteSpace(host) ||
            port is not (465 or 587))
        {
            throw new SmtpSendException(
                SmtpSendFailureKind.Configuration,
                "Invalid SMTP host or port configuration.");
        }

        var securityOption = port == 465
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;

        using var stream = new MemoryStream(mimeMessage);

        var message = await MimeMessage.LoadAsync(
            stream,
            cancellationToken);

        if (string.IsNullOrWhiteSpace(message.MessageId))
        {
            message.MessageId =
                $"{Guid.NewGuid():N}@{senderEmail[(senderEmail.LastIndexOf('@') + 1)..]}";
        }

        using var client = new SmtpClient();

        client.Timeout = settings.Timeout > 0
            ? settings.Timeout
            : 60000;

        var sendStarted = false;
        var operation = "dns";

        try
        {
            logger.LogInformation(
                "SMTP configuration: Host={Host}, Port={Port}, Security={Security}",
                host,
                port,
                securityOption);

            // Verify DNS resolution inside API process.
            var addresses = await Dns.GetHostAddressesAsync(
                host,
                cancellationToken);

            foreach (var address in addresses)
            {
                logger.LogInformation(
                    "SMTP DNS resolved: {Address}, Family={Family}",
                    address,
                    address.AddressFamily);
            }

            // Establish SMTP connection.
            operation = "connect";

            await client.ConnectAsync(
                host,
                port,
                securityOption,
                cancellationToken);

            logger.LogInformation(
                "SMTP connected successfully. IsSecure={IsSecure}",
                client.IsSecure);

            // Authenticate Gmail account.
            operation = "authenticate";

            await client.AuthenticateAsync(
                senderEmail,
                appPassword,
                cancellationToken);

            logger.LogInformation(
                "SMTP authenticated successfully.");

            // Send email.
            operation = "send";
            sendStarted = true;

            await client.SendAsync(
                message,
                cancellationToken);

            logger.LogInformation(
                "Email submitted successfully. MessageId={MessageId}",
                message.MessageId);

            return message.MessageId;
        }
        catch (MailKit.Security.AuthenticationException exception)
        {
            logger.LogError(
                "SMTP authentication failed. Type={ExceptionType}",
                exception.GetType().Name);

            throw new SmtpSendException(
                SmtpSendFailureKind.Authentication,
                "SMTP authentication failed. Verify the configured sender email and Gmail App Password.",
                exception);
        }
        catch (Exception exception) when (
            exception is SslHandshakeException or
            System.Security.Authentication.AuthenticationException)
        {
            logger.LogError(
                exception,
                "SMTP TLS negotiation failed. Host={Host}, Port={Port}",
                host,
                port);

            throw new SmtpSendException(
                sendStarted
                    ? SmtpSendFailureKind.Unknown
                    : SmtpSendFailureKind.Unavailable,
                sendStarted
                    ? "SMTP submission status is unknown. Check Email History before retrying."
                    : "SMTP secure connection negotiation failed.",
                exception);
        }
        catch (SmtpCommandException exception)
        {
            var quotaFailure =
                exception.StatusCode ==
                    SmtpStatusCode.ExceededStorageAllocation ||
                exception.Message.Contains(
                    "quota",
                    StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains(
                    "daily limit",
                    StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains(
                    "rate limit",
                    StringComparison.OrdinalIgnoreCase);

            var recipientFailure =
                exception.ErrorCode ==
                    SmtpErrorCode.RecipientNotAccepted;

            logger.LogWarning(
                "SMTP command failed. Operation={Operation}, StatusCode={StatusCode}, ErrorCode={ErrorCode}",
                operation,
                exception.StatusCode,
                exception.ErrorCode);

            throw new SmtpSendException(
                quotaFailure
                    ? SmtpSendFailureKind.Quota
                    : recipientFailure
                        ? SmtpSendFailureKind.Rejected
                        : SmtpSendFailureKind.Unavailable,
                quotaFailure
                    ? "Gmail SMTP rejected the message because of a quota or sending limit."
                    : recipientFailure
                        ? "Gmail SMTP rejected this recipient."
                        : "Gmail SMTP refused the message; remaining batch messages were stopped.",
                exception);
        }
        catch (Exception exception) when (
            exception is IOException or
            SocketException or
            SmtpProtocolException or
            TimeoutException)
        {
            var socketException =
                exception as SocketException ??
                exception.GetBaseException() as SocketException;

            var socketError = socketException?.SocketErrorCode;

            logger.LogError(
                exception,
                "SMTP failed. Operation={Operation}, Host={Host}, Port={Port}, SocketError={SocketError}",
                operation,
                host,
                port,
                socketError);

            var connectionMessage = socketError switch
            {
                SocketError.ConnectionRefused =>
                    $"Connection to Gmail SMTP was refused on port {port}.",

                SocketError.TimedOut =>
                    $"Connection to Gmail SMTP timed out on port {port}.",

                SocketError.HostNotFound =>
                    $"The API host could not resolve {host}.",

                SocketError.NetworkUnreachable =>
                    "The API host network is unreachable.",

                SocketError.ConnectionReset =>
                    "The SMTP connection was reset.",

                _ when exception is TimeoutException =>
                    $"Gmail SMTP connection timed out on port {port}.",

                _ =>
                    $"SMTP {operation} failed for {host}:{port}. Check API logs for details."
            };

            throw new SmtpSendException(
                sendStarted
                    ? SmtpSendFailureKind.Unknown
                    : SmtpSendFailureKind.Unavailable,
                sendStarted
                    ? "SMTP did not confirm whether the message was accepted. Check Email History before retrying."
                    : connectionMessage,
                exception);
        }
        finally
        {
            if (client.IsConnected)
            {
                try
                {
                    using var disconnectTimeout =
                        new CancellationTokenSource(
                            TimeSpan.FromSeconds(10));

                    await client.DisconnectAsync(
                        true,
                        disconnectTimeout.Token);
                }
                catch (Exception exception)
                {
                    logger.LogWarning(
                        "SMTP disconnect failed ({ExceptionType}).",
                        exception.GetType().Name);
                }
            }
        }
    }
}
