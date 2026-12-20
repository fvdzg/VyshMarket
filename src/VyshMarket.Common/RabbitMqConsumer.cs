using System.Text;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace VyshMarket.Common;

public static class RabbitMqConsumer
{
    public static async Task RunAsync(
        string host,
        string queue,
        Func<Guid, string, CancellationToken, Task> handler,
        ILogger logger,
        CancellationToken ct)
    {
        await using var connection = await RabbitMqConnection.ConnectAsync(host, ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

        await channel.QueueDeclareAsync(
            queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: ct);

        await channel.BasicQosAsync(0, 10, false, ct);

        var consumer = new AsyncEventingBasicConsumer(channel);

        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                if (!Guid.TryParse(ea.BasicProperties.MessageId, out var messageId))
                {
                    logger.LogWarning("Сообщение без корректного MessageId отброшено ({Queue})", queue);
                    await channel.BasicAckAsync(ea.DeliveryTag, false, ct);
                    return;
                }

                var body = Encoding.UTF8.GetString(ea.Body.Span);
                await handler(messageId, body, ct);
                await channel.BasicAckAsync(ea.DeliveryTag, false, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Ошибка обработки сообщения из {Queue}, возвращаем в очередь", queue);
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
                await channel.BasicNackAsync(ea.DeliveryTag, false, true, ct);
            }
        };

        await channel.BasicConsumeAsync(queue, false, consumer, ct);

        try
        {
            await Task.Delay(Timeout.Infinite, ct);
        }
        catch (OperationCanceledException)
        {
        }
    }
}