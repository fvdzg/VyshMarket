using System.Text.Json;
using VyshMarket.Common;

namespace PaymentsService;

public class PaymentRequestConsumer(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<PaymentRequestConsumer> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var host = configuration["RabbitMq:Host"]!;
        return RabbitMqConsumer.RunAsync(host, Queues.PaymentRequests, HandleAsync, logger, stoppingToken);
    }

    private async Task HandleAsync(Guid messageId, string body, CancellationToken ct)
    {
        var request = JsonSerializer.Deserialize<PaymentRequested>(body)!;

        using var scope = scopeFactory.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<PaymentProcessor>();

        await processor.ProcessAsync(messageId, request, ct);
    }
}