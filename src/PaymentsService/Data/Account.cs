namespace PaymentsService.Data;

public class Account
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public decimal Balance { get; set; }
    public int Version { get; set; }
}