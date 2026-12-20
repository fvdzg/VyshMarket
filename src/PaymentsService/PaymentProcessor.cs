using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PaymentsService.Data;
using VyshMarket.Common;

namespace PaymentsService;

public class PaymentProcessor(PaymentsDbContext db)
{
    private const int MaxAttempts = 5;

    public async Task ProcessAsync(Guid messageId, PaymentRequested request, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();

            if (await db.InboxMessages.AnyAsync(i => i.MessageId == messageId, ct))
            {
                return;
            }

            db.InboxMessages.Add(new InboxMessage { MessageId = messageId });

            if (!await db.Payments.AnyAsync(p => p.OrderId == request.OrderId, ct))
            {
                await ChargeAsync(request, ct);
            }

            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
            }
        }
    }

    private async Task ChargeAsync(PaymentRequested request, CancellationToken ct)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.UserId == request.UserId, ct);

        string? reason = null;

        if (account is null)
        {
            reason = "Account not found";
        }
        else if (account.Balance < request.Amount)
        {
            reason = "Insufficient funds";
        }
        else
        {
            account.Balance -= request.Amount;
            account.Version++;
        }

        var success = reason is null;

        db.Payments.Add(new Payment
        {
            OrderId = request.OrderId,
            UserId = request.UserId,
            Amount = request.Amount,
            Success = success,
            Reason = reason
        });

        var result = new PaymentProcessed(request.OrderId, success, reason);

        db.OutboxMessages.Add(new OutboxMessage
        {
            Queue = Queues.PaymentResults,
            Payload = JsonSerializer.Serialize(result)
        });
    }
}