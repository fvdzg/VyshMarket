using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrdersService.Data;
using VyshMarket.Common;

namespace OrdersService;

public class PaymentResultConsumer(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<PaymentResultConsumer> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var host = configuration["RabbitMq:Host"]!;
        return RabbitMqConsumer.RunAsync(host, Queues.PaymentResults, HandleAsync, logger, stoppingToken);
    }

    private async Task HandleAsync(Guid messageId, string body, CancellationToken ct)
    {
        var result = JsonSerializer.Deserialize<PaymentProcessed>(body)!;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();

        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == result.OrderId, ct);

        if (order is null)
        {
            logger.LogWarning("Получен результат оплаты для неизвестного заказа {OrderId}", result.OrderId);
            return;
        }

        if (order.Status != OrderStatus.New)
        {
            return;
        }

        order.Status = result.Success ? OrderStatus.Finished : OrderStatus.Cancelled;
        await db.SaveChangesAsync(ct);
    }
}