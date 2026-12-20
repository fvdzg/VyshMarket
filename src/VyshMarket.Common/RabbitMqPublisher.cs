using System.Text;
using RabbitMQ.Client;

namespace VyshMarket.Common;

public sealed class RabbitMqPublisher(string host) : IAsyncDisposable
{
    private IConnection? _connection;
    private IChannel? _channel;

    public async Task PublishAsync(string queue, Guid messageId, string payload, CancellationToken ct)
    {
        var channel = await GetChannelAsync(ct);

        await channel.QueueDeclareAsync(
            queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: ct);

        var properties = new BasicProperties
        {
            MessageId = messageId.ToString(),
            Persistent = true,
            ContentType = "application/json"
        };

        await channel.BasicPublishAsync(
            string.Empty,
            queue,
            false,
            properties,
            Encoding.UTF8.GetBytes(payload),
            ct);
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true })
        {
            return _channel;
        }

        _connection ??= await RabbitMqConnection.ConnectAsync(host, ct);

        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);

        _channel = await _connection.CreateChannelAsync(options, ct);
        return _channel;
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }
}