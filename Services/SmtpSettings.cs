namespace mail_automation.Services;

public sealed class SmtpSettings
{
    public string Host { get; set; } = "smtp.gmail.com";

    public int Port { get; set; } = 465;

    public string SenderEmail { get; set; } = string.Empty;

    public string AppPassword { get; set; } = string.Empty;

    public int Timeout { get; set; } = 60000;
}

public sealed class ApplicationAuthSettings
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
}
