using RabbitMQ.Client;

namespace VyshMarket.Common;

public static class RabbitMqConnection
{
    public static async Task<IConnection> ConnectAsync(string host, CancellationToken ct)
    {
        var factory = new ConnectionFactory { HostName = host };

        while (true)
        {
            try
            {
                return await factory.CreateConnectionAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }
}