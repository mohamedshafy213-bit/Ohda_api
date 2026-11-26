using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

[Table("outbox_events")]
public class OutboxEvent : TenantBaseTable
{
    [Required]
    [MaxLength(100)]
    [Column("event_type")]
    public string EventType { get; set; } = string.Empty;

    [Required]
    [Column("payload_json")]
    public string PayloadJson { get; set; } = string.Empty;

    [Column("payload")]
    public string? Payload { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "Pending"; // "Pending", "Processed", "Failed"

    [Column("processed_at")]
    public DateTime? ProcessedAt { get; set; }

    [MaxLength(1000)]
    [Column("error_message")]
    public string? ErrorMessage { get; set; }

    [Column("retry_count")]
    public int RetryCount { get; set; } = 0;
}
