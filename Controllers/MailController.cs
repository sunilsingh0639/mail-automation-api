using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Entities;
using mail_automation.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.DataProtection;

namespace mail_automation.Controllers;

[ApiController]
[Authorize]
[Route("api/mail")]
public class MailController(
    CareerMailerDbContext db,
    ICurrentUserService current,
    IEmailMessageSender emailSender,
    MimeMessageFactory mimeFactory,
    IDataProtectionProvider dataProtectionProvider,
    ILogger<MailController> logger) : ControllerBase
{
    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] SendMailRequest request)
    {
        var recipients = ValidateRecipients(request.Recipients);
        if (recipients.Count == 0)
            return BadRequest(new ApiResponse<object>(false, "At least one valid recipient is required", null));

        var template = await ResolveTemplateAsync(request);
        var resume = await ResolveResumeAsync(request);
        if (template == null) return BadRequest(new ApiResponse<object>(false, "A mail template is required", null));
        if (resume == null) return BadRequest(new ApiResponse<object>(false, "A resume is required", null));

        var subject = request.Subject ?? template.EmailSubject;
        var bodyHtml = request.BodyHtml ?? template.EmailBodyHtml;
        var bodyText = request.BodyText ?? template.EmailBodyPlainText;
        try
        {
            mimeFactory.ValidateContent(subject, bodyText, bodyHtml);
            await MimeMessageFactory.ValidateResumeAsync(resume, HttpContext.RequestAborted);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or FileNotFoundException)
        {
            return BadRequest(new ApiResponse<object>(false, exception.Message, null));
        }

        return Ok(new ApiResponse<object>(true, "Mail preview created", new
        {
            recipients,
            subject,
            bodyHtml,
            bodyText,
            resume = new { resume.Id, resume.OriginalFileName, resume.FileSize }
        }));
    }

    [HttpPost("send")]
    public Task<IActionResult> Send(
        [FromBody] SendMailRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey) =>
        SendInternal(request, idempotencyKey, requireSingleRecipient: true);

    [HttpPost("send-batch")]
    public Task<IActionResult> SendBatch(
        [FromBody] SendMailRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey) =>
        SendInternal(request, idempotencyKey, requireSingleRecipient: false);

    [HttpGet("status/{id}")]
    public async Task<IActionResult> Status(string id)
    {
        var batch = await db.EmailBatches.FirstOrDefaultAsync(x => x.BatchId == id && x.UserId == current.UserId);
        if (batch == null) return NotFound(new ApiResponse<object>(false, "Batch not found", null));
        return Ok(new ApiResponse<object>(true, "Batch status loaded", new
        {
            batchId = id,
            batch.Status,
            batch.TotalRecipients,
            batch.SentCount,
            batch.FailedCount,
            batch.UnknownCount,
            batch.PendingCount,
            items = await db.EmailHistory.Where(x => x.BatchId == id && x.UserId == current.UserId).ToListAsync()
        }));
    }

    private async Task<IActionResult> SendInternal(SendMailRequest request, string? idempotencyKey, bool requireSingleRecipient)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 128)
            return BadRequest(new ApiResponse<object>(false, "A valid Idempotency-Key header is required", null));

        var recipients = ValidateRecipients(request.Recipients);
        if (recipients.Count == 0)
            return BadRequest(new ApiResponse<object>(false, "At least one valid recipient is required", null));
        if (requireSingleRecipient && recipients.Count != 1)
            return BadRequest(new ApiResponse<object>(false, "This endpoint accepts exactly one unique recipient", null));
        if (!requireSingleRecipient && recipients.Count > 100)
            return BadRequest(new ApiResponse<object>(false, "A batch can contain at most 100 unique recipients", null));
        var requestHash = ComputeRequestHash(request, recipients);
        var existing = await db.EmailBatches.FirstOrDefaultAsync(
            x => x.UserId == current.UserId && x.IdempotencyKey == idempotencyKey);
        if (existing != null)
            return await IdempotentResponse(existing, requestHash);

        var smtpConfiguration = await db.UserSmtpConfigurations
            .FirstOrDefaultAsync(x => x.UserId == current.UserId);
        if (smtpConfiguration == null ||
            !smtpConfiguration.IsConfigured ||
            !smtpConfiguration.IsEnabled ||
            smtpConfiguration.RequiresReauthentication)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ApiResponse<object>(false, "SMTP_NOT_CONFIGURED", null));

        string appPassword;
        try
        {
            appPassword = dataProtectionProvider
                .CreateProtector("CareerMailer.UserSmtp.AppPassword.v1")
                .Unprotect(smtpConfiguration.AppPasswordEncrypted);
        }
        catch (Exception)
        {
            smtpConfiguration.RequiresReauthentication = true;
            smtpConfiguration.IsConfigured = false;
            smtpConfiguration.UpdatedDate = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ApiResponse<object>(false, "SMTP_REAUTHENTICATION_REQUIRED", null));
        }

        var template = await ResolveTemplateAsync(request);
        var resume = await ResolveResumeAsync(request);
        if (template == null || resume == null)
            return BadRequest(new ApiResponse<object>(false, "Template or resume not found", null));

        var subject = request.Subject ?? template.EmailSubject;
        var bodyHtml = request.BodyHtml ?? template.EmailBodyHtml;
        var bodyText = request.BodyText ?? template.EmailBodyPlainText;
        try
        {
            mimeFactory.ValidateContent(subject, bodyText, bodyHtml);
            await MimeMessageFactory.ValidateResumeAsync(resume, HttpContext.RequestAborted);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or FileNotFoundException)
        {
            return BadRequest(new ApiResponse<object>(false, exception.Message, null));
        }

        var sender = await current.GetAuthenticatedUserAsync(db);
        if (sender == null)
            return Unauthorized(new ApiResponse<object>(false, "Authenticated user record not found.", null));
        var senderDisplayName = await db.UserSettings
            .Where(x => x.UserId == current.UserId)
            .Select(x => x.SenderDisplayName)
            .FirstOrDefaultAsync();
        var senderEmail = smtpConfiguration.SenderEmail.Trim();
        if (!string.Equals(senderEmail, sender.Email, StringComparison.OrdinalIgnoreCase))
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ApiResponse<object>(false, "SMTP sender does not belong to the authenticated user.", null));
        var smtpSettings = new SmtpSettings
        {
            Host = smtpConfiguration.Host,
            Port = smtpConfiguration.Port,
            SenderEmail = senderEmail,
            AppPassword = appPassword,
            Timeout = 60000
        };

        var batch = new EmailBatch
        {
            UserId = current.UserId,
            BatchId = Guid.NewGuid().ToString(),
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            TotalRecipients = recipients.Count,
            PendingCount = recipients.Count,
            Status = "Processing"
        };
        var histories = recipients.Select(recipient => new EmailHistory
        {
            UserId = current.UserId,
            BatchId = batch.BatchId,
            SenderEmail = senderEmail,
            RecipientEmail = recipient,
            Subject = subject,
            Body = bodyHtml,
            MailTemplateId = template.Id,
            ResumeId = resume.Id,
            ResumeFileName = resume.OriginalFileName,
            ResumeVersion = resume.Version,
            SubmissionStatus = "Pending"
        }).ToList();
        db.EmailBatches.Add(batch);
        db.EmailHistory.AddRange(histories);
        try
        {
            await db.SaveChangesAsync(HttpContext.RequestAborted);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var winner = await db.EmailBatches.FirstOrDefaultAsync(
                x => x.UserId == current.UserId && x.IdempotencyKey == idempotencyKey);
            if (winner == null) throw;
            return await IdempotentResponse(winner, requestHash);
        }

        var stopped = false;
        for (var index = 0; index < recipients.Count; index++)
        {
            var history = histories[index];
            try
            {
                var mime = await mimeFactory.CreateAsync(
                    senderEmail,
                    string.IsNullOrWhiteSpace(senderDisplayName) ? sender.DisplayName : senderDisplayName,
                    history.RecipientEmail,
                    subject,
                    bodyText,
                    bodyHtml,
                    resume,
                    HttpContext.RequestAborted);
                history.MessageId = await emailSender.SendAsync(
                    mime,
                    smtpSettings,
                    HttpContext.RequestAborted);
                history.SubmissionStatus = "Sent";
                history.SentDate = DateTime.UtcNow;
                batch.SentCount++;
            }
            catch (SmtpSendException exception)
            {
                history.SubmissionStatus = exception.Kind == SmtpSendFailureKind.Unknown ? "Unknown" : "Failed";
                history.ErrorMessage = exception.Message;
                if (exception.Kind == SmtpSendFailureKind.Unknown) batch.UnknownCount++;
                else batch.FailedCount++;
                if (exception.Kind == SmtpSendFailureKind.Authentication)
                {
                    smtpConfiguration.RequiresReauthentication = true;
                    smtpConfiguration.IsConfigured = false;
                    smtpConfiguration.UpdatedDate = DateTime.UtcNow;
                    await db.SaveChangesAsync(CancellationToken.None);
                }
                stopped = exception.Kind != SmtpSendFailureKind.Rejected;
            }
            catch (HttpRequestException)
            {
                history.SubmissionStatus = "Unknown";
                history.ErrorMessage = "SMTP did not confirm whether the message was accepted. Check submission status before retrying.";
                batch.UnknownCount++;
                stopped = true;
                logger.LogWarning("SMTP submission outcome is unknown.");
            }
            catch (TaskCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
            {
                history.SubmissionStatus = "Unknown";
                history.ErrorMessage = "SMTP did not confirm whether the message was accepted. Check submission status before retrying.";
                batch.UnknownCount++;
                stopped = true;
                logger.LogWarning("SMTP submission timed out; outcome is unknown.");
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidDataException or FileNotFoundException)
            {
                history.SubmissionStatus = "Failed";
                history.ErrorMessage = exception.Message;
                batch.FailedCount++;
            }
            catch (Exception exception)
            {
                history.SubmissionStatus = "Unknown";
                history.ErrorMessage = "SMTP did not confirm whether the message was accepted. Check Email History before retrying.";
                batch.UnknownCount++;
                stopped = true;
                logger.LogError("Unexpected send outcome. ExceptionType={ExceptionType}", exception.GetType().Name);
            }

            batch.PendingCount--;
            await db.SaveChangesAsync(CancellationToken.None);
            if (stopped) break;
            if (index < recipients.Count - 1)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), HttpContext.RequestAborted);
                }
                catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        batch.Status = batch.PendingCount > 0
            ? "Interrupted"
            : batch.FailedCount + batch.UnknownCount > 0
                ? "Partial"
                : "Completed";
        if (batch.PendingCount == 0) batch.CompletedDate = DateTime.UtcNow;
        await db.SaveChangesAsync(CancellationToken.None);

        return Ok(new ApiResponse<object>(true, "Mail submission processed", new
        {
            batchId = batch.BatchId,
            batch.Status,
            batch.TotalRecipients,
            batch.SentCount,
            batch.FailedCount,
            batch.UnknownCount,
            batch.PendingCount,
            results = histories.Select(x => new { recipient = x.RecipientEmail, status = x.SubmissionStatus, x.MessageId, x.ErrorMessage })
        }));
    }

    private async Task<IActionResult> IdempotentResponse(EmailBatch batch, string requestHash)
    {
        if (string.IsNullOrWhiteSpace(batch.RequestHash) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(batch.RequestHash),
                Encoding.ASCII.GetBytes(requestHash)))
            return Conflict(new ApiResponse<object>(false, "Idempotency-Key was already used for a different request", null));

        var histories = await db.EmailHistory
            .Where(x => x.UserId == current.UserId && x.BatchId == batch.BatchId)
            .OrderBy(x => x.Id)
            .ToListAsync();
        return Ok(new ApiResponse<object>(true, "Existing idempotent submission returned", new
        {
            batchId = batch.BatchId,
            batch.Status,
            batch.TotalRecipients,
            batch.SentCount,
            batch.FailedCount,
            batch.UnknownCount,
            batch.PendingCount,
            results = histories.Select(x => new { recipient = x.RecipientEmail, status = x.SubmissionStatus, x.MessageId, x.ErrorMessage })
        }));
    }

    private async Task<MailTemplate?> ResolveTemplateAsync(SendMailRequest request) =>
        request.TemplateId.HasValue
            ? await db.MailTemplates.FirstOrDefaultAsync(x => x.Id == request.TemplateId && x.UserId == current.UserId)
            : await db.MailTemplates.FirstOrDefaultAsync(x => x.UserId == current.UserId && x.IsDefault && x.IsActive);

    private async Task<Resume?> ResolveResumeAsync(SendMailRequest request) =>
        request.ResumeId.HasValue
            ? await db.Resumes.FirstOrDefaultAsync(x => x.Id == request.ResumeId && x.UserId == current.UserId && x.IsActive)
            : await db.Resumes.Where(x => x.UserId == current.UserId && x.IsActive)
                .OrderByDescending(x => x.UploadedAt)
                .FirstOrDefaultAsync();

    private static List<string> ValidateRecipients(List<string>? recipients) =>
        (recipients ?? [])
            .Select(x => x?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x) && MailAddress.TryCreate(x, out _))
            .Select(x => x!.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static string ComputeRequestHash(SendMailRequest request, IReadOnlyList<string> recipients)
    {
        var content = System.Text.Json.JsonSerializer.Serialize(new
        {
            recipients,
            request.TemplateId,
            request.ResumeId,
            request.Subject,
            request.BodyHtml,
            request.BodyText
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }

}
