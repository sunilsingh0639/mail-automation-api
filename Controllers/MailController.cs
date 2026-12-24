using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Entities;
using mail_automation.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers;

[ApiController]
[Authorize]
[Route("api/mail")]
public class MailController(
    CareerMailerDbContext db,
    ICurrentUserService current,
    IDataProtectionProvider protection,
    IHttpClientFactory httpFactory,
    IEmailMessageSender emailSender,
    MimeMessageFactory mimeFactory,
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

        var account = await db.GoogleAccounts.Include(x => x.User)
            .FirstOrDefaultAsync(x => x.UserId == current.UserId && x.IsConnected);
        if (account == null) return Conflict(new ApiResponse<object>(false, "Gmail account is not connected", null));
        if (account.Scope?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("https://mail.google.com/", StringComparer.Ordinal) != true)
            return Conflict(new ApiResponse<object>(false, "Reconnect Gmail and approve the required Gmail SMTP access.", null));

        var tokenProtector = protection.CreateProtector("CareerMailer.GoogleOAuth.Tokens");
        var accessToken = account.AccessTokenEncrypted == null
            ? null
            : tokenProtector.Unprotect(account.AccessTokenEncrypted);
        if (account.AccessTokenExpiresAt <= DateTime.UtcNow && !string.IsNullOrWhiteSpace(account.RefreshTokenEncrypted))
        {
            accessToken = await RefreshTokenAsync(account, tokenProtector);
        }
        if (string.IsNullOrWhiteSpace(accessToken))
            return Conflict(new ApiResponse<object>(false, "Gmail authorization is expired. Reconnect the account.", null));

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
            SenderEmail = account.Email,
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
                    account.Email,
                    account.User?.DisplayName,
                    history.RecipientEmail,
                    subject,
                    bodyText,
                    bodyHtml,
                    resume,
                    HttpContext.RequestAborted);
                history.GmailMessageId = await emailSender.SendAsync(
                    accessToken,
                    mime,
                    HttpContext.RequestAborted);
                history.SubmissionStatus = "Sent";
                history.SentDate = DateTime.UtcNow;
                batch.SentCount++;
            }
            catch (GmailSendException exception)
            {
                history.SubmissionStatus = exception.Kind == GmailSendFailureKind.Unknown ? "Unknown" : "Failed";
                history.ErrorMessage = exception.Message;
                if (exception.Kind == GmailSendFailureKind.Unknown) batch.UnknownCount++;
                else batch.FailedCount++;
                stopped = exception.Kind is GmailSendFailureKind.Authorization or GmailSendFailureKind.Quota or GmailSendFailureKind.Unknown;
            }
            catch (HttpRequestException)
            {
                history.SubmissionStatus = "Unknown";
                history.ErrorMessage = "Gmail's response was inconclusive. Check submission status before retrying.";
                batch.UnknownCount++;
                stopped = true;
                logger.LogWarning("Gmail request outcome is unknown for a submission.");
            }
            catch (TaskCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
            {
                history.SubmissionStatus = "Unknown";
                history.ErrorMessage = "Gmail's response was inconclusive. Check submission status before retrying.";
                batch.UnknownCount++;
                stopped = true;
                logger.LogWarning("Gmail request timed out; submission outcome is unknown.");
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
                history.ErrorMessage = "Gmail's response was inconclusive. Check submission status before retrying.";
                batch.UnknownCount++;
                stopped = true;
                logger.LogError("Unexpected send outcome. ExceptionType={ExceptionType}", exception.GetType().Name);
            }

            batch.PendingCount--;
            await db.SaveChangesAsync(CancellationToken.None);
            if (stopped) break;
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
            results = histories.Select(x => new { recipient = x.RecipientEmail, status = x.SubmissionStatus, x.GmailMessageId, x.ErrorMessage })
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
            results = histories.Select(x => new { recipient = x.RecipientEmail, status = x.SubmissionStatus, x.GmailMessageId, x.ErrorMessage })
        }));
    }

    private async Task<MailTemplate?> ResolveTemplateAsync(SendMailRequest request) =>
        request.TemplateId.HasValue
            ? await db.MailTemplates.FirstOrDefaultAsync(x => x.Id == request.TemplateId && x.UserId == current.UserId)
            : await db.MailTemplates.FirstOrDefaultAsync(x => x.UserId == current.UserId && x.IsDefault && x.IsActive);

    private async Task<Resume?> ResolveResumeAsync(SendMailRequest request) =>
        request.ResumeId.HasValue
            ? await db.Resumes.FirstOrDefaultAsync(x => x.Id == request.ResumeId && x.UserId == current.UserId && x.IsActive)
            : await db.Resumes.FirstOrDefaultAsync(x => x.UserId == current.UserId && x.IsDefault && x.IsActive);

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

    private async Task<string?> RefreshTokenAsync(GoogleAccount account, IDataProtector protector)
    {
        if (string.IsNullOrWhiteSpace(account.RefreshTokenEncrypted)) return null;
        var refreshToken = protector.Unprotect(account.RefreshTokenEncrypted);
        var form = new Dictionary<string, string>
        {
            ["client_id"] = HttpContext.RequestServices.GetRequiredService<IConfiguration>()["GoogleOAuth:ClientId"] ?? "",
            ["client_secret"] = HttpContext.RequestServices.GetRequiredService<IConfiguration>()["GoogleOAuth:ClientSecret"] ?? "",
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token"
        };
        var response = await httpFactory.CreateClient().PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form));
        if (!response.IsSuccessStatusCode) return null;
        using var doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var accessToken = doc.RootElement.GetProperty("access_token").GetString();
        var expires = doc.RootElement.TryGetProperty("expires_in", out var expiresElement) ? expiresElement.GetInt32() : 3600;
        account.AccessTokenEncrypted = protector.Protect(accessToken ?? "");
        account.AccessTokenExpiresAt = DateTime.UtcNow.AddSeconds(expires - 60);
        if (doc.RootElement.TryGetProperty("scope", out var scopeElement) && !string.IsNullOrWhiteSpace(scopeElement.GetString()))
            account.Scope = scopeElement.GetString();
        await db.SaveChangesAsync();
        return accessToken;
    }
}
