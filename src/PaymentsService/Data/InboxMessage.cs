namespace PaymentsService.Data;

public class InboxMessage
{
    public Guid MessageId { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
}