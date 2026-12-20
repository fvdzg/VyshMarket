namespace VyshMarket.Common;

public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Queue { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
}