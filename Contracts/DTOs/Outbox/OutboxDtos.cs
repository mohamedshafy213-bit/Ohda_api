namespace Contracts.DTOs.Outbox;

public class OutboxEventDto
{
    public int Id { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime? CreatedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public string? ErrorMessage { get; set; }
    public int RetryCount { get; set; }
    public int BranchId { get; set; }
}

public class MarkProcessedDto
{
    public bool Success { get; set; } = true;
    public string? ErrorMessage { get; set; }
}
