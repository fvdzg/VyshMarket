namespace VyshMarket.Common;

public record PaymentRequested(Guid OrderId, string UserId, decimal Amount);

public record PaymentProcessed(Guid OrderId, bool Success, string? Reason);