using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using mail_automation.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace mail_automation.Services;

public sealed class MimeMessageFactory(IHostEnvironment environment, ILogger<MimeMessageFactory> logger)
{
    private const long MaxBodyLength = 1_000_000;
    private const string PdfContentType = "application/pdf";
    private const string DocxContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    public void ValidateContent(string subject, string bodyText, string bodyHtml)
    {
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 998 || subject.Any(char.IsControl))
            throw new ArgumentException("Subject must be non-empty, at most 998 characters, and contain no control characters.");
        if (string.IsNullOrWhiteSpace(bodyText) || bodyText.Length > MaxBodyLength)
            throw new ArgumentException("Plain text body is required and must be at most 1 MB.");
        if (bodyText.Any(character => char.IsControl(character) && character is not ('\r' or '\n' or '\t')))
            throw new ArgumentException("Plain text body contains unsupported control characters.");
        if (string.IsNullOrWhiteSpace(bodyHtml) || bodyHtml.Length > MaxBodyLength)
            throw new ArgumentException("HTML body is required and must be at most 1 MB.");
        if (bodyHtml.Any(character => char.IsControl(character) && character is not ('\r' or '\n' or '\t')))
            throw new ArgumentException("HTML body contains unsupported control characters.");

        var htmlText = HtmlToText(bodyHtml);
        if (!string.Equals(NormalizeText(bodyText), NormalizeText(htmlText), StringComparison.Ordinal))
            throw new ArgumentException("Plain text and HTML email bodies must contain the same text.");
    }

    public async Task<byte[]> CreateAsync(
        string fromEmail,
        string? fromDisplayName,
        string toEmail,
        string subject,
        string bodyText,
        string bodyHtml,
        Resume resume,
        CancellationToken cancellationToken = default)
    {
        ValidateContent(subject, bodyText, bodyHtml);
        var contentType = await ValidateResumeAsync(resume, cancellationToken);

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(string.IsNullOrWhiteSpace(fromDisplayName) ? fromEmail : fromDisplayName, fromEmail));
        message.To.Add(MailboxAddress.Parse(toEmail));
        message.Subject = subject;
        message.MessageId = $"{Guid.NewGuid():N}@{fromEmail[(fromEmail.LastIndexOf('@') + 1)..]}";
        var builder = new BodyBuilder { TextBody = bodyText, HtmlBody = bodyHtml };
        builder.Attachments.Add(resume.OriginalFileName, await File.ReadAllBytesAsync(resume.FilePath, cancellationToken), contentType);
        message.Body = builder.ToMessageBody();

        using var stream = new MemoryStream();
        var format = FormatOptions.Default.Clone();
        format.NewLineFormat = NewLineFormat.Dos;
        await message.WriteToAsync(format, stream, cancellationToken);
        var bytes = stream.ToArray();

        var malformedLineEnding = false;
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n' && (i == 0 || bytes[i - 1] != (byte)'\r') ||
                bytes[i] == (byte)'\r' && (i + 1 >= bytes.Length || bytes[i + 1] != (byte)'\n'))
            {
                malformedLineEnding = true;
                break;
            }
        }
        if (malformedLineEnding)
            throw new InvalidDataException("MIME serialization did not produce RFC-compliant CRLF line endings.");

        if (environment.IsDevelopment())
        {
            using var parsedStream = new MemoryStream(bytes);
            var parsed = await MimeMessage.LoadAsync(parsedStream, cancellationToken);
            logger.LogDebug(
                "Validated MIME message: multipart={IsMultipart}, attachmentCount={AttachmentCount}, byteLength={ByteLength}, CRLF=true",
                parsed.Body is Multipart,
                parsed.Attachments.Count(),
                bytes.Length);
        }
        return bytes;
    }

    public static async Task<ContentType> ValidateResumeAsync(Resume resume, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(resume.OriginalFileName);
        if (!File.Exists(resume.FilePath))
            throw new FileNotFoundException("The selected resume file is missing.");

        await using var stream = File.OpenRead(resume.FilePath);
        if (stream.Length == 0 || stream.Length > 10 * 1024 * 1024 || stream.Length != resume.FileSize)
            throw new InvalidDataException("Resume file size does not match its stored metadata or exceeds the allowed size.");
        var signature = new byte[8];
        var read = await stream.ReadAsync(signature.AsMemory(), cancellationToken);
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(resume.ContentType, PdfContentType, StringComparison.OrdinalIgnoreCase) &&
            read >= 5 && signature.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
        {
            var tailLength = (int)Math.Min(1024, stream.Length);
            var tail = new byte[tailLength];
            stream.Position = stream.Length - tailLength;
            await stream.ReadExactlyAsync(tail, cancellationToken);
            if (Encoding.ASCII.GetString(tail).Contains("%%EOF", StringComparison.Ordinal))
                return ContentType.Parse(PdfContentType);
        }

        if (extension.Equals(".docx", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(resume.ContentType, DocxContentType, StringComparison.OrdinalIgnoreCase) &&
            read >= 4 && signature.AsSpan(0, 4).SequenceEqual(new byte[] { 0x50, 0x4B, 0x03, 0x04 }))
        {
            stream.Position = 0;
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.GetEntry("[Content_Types].xml") != null && archive.GetEntry("word/document.xml") != null)
                return ContentType.Parse(DocxContentType);
        }

        throw new InvalidDataException("Resume file content does not match a supported PDF or DOCX MIME type.");
    }

    private static string HtmlToText(string html)
    {
        var withoutActiveContent = Regex.Replace(html, @"(?is)<(script|style)\b[^>]*>.*?</\1\s*>", " ");
        var withBreaks = Regex.Replace(withoutActiveContent, @"(?i)<br\s*/?>|</(?:p|div|li|tr|h[1-6])\s*>", " ");
        return WebUtility.HtmlDecode(Regex.Replace(withBreaks, @"<[^>]+>", " "));
    }

    private static string NormalizeText(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
