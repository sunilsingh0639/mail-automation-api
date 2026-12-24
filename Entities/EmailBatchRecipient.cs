namespace mail_automation.Entities;

public class EmailBatchRecipient
{
    public int Id { get; set; }
    public int EmailBatchId { get; set; }
    public string RecipientEmail { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public string? ErrorMessage { get; set; }
}
