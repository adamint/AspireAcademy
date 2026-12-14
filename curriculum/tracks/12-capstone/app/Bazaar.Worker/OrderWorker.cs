using System.Diagnostics;
using System.Text.Json;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

sealed class OrderWorker(IConnection connection, NpgsqlDataSource dataSource, ILogger<OrderWorker> logger) : BackgroundService
{
    private const string QueueName = "order-placed";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly ActivitySource Tracing = new("Bazaar.Worker");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await WaitForSchemaAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            var order = JsonSerializer.Deserialize<OrderPlaced>(delivery.Body.Span, JsonOptions)
                ?? throw new InvalidOperationException("Missing order payload.");
            using var activity = Tracing.StartActivity("order dispatch", ActivityKind.Consumer, TraceHeaders.Extract(delivery.BasicProperties));
            activity?.SetTag("bazaar.order.product_id", order.ProductId);
            await using var command = dataSource.CreateCommand(Dispatch.UpdateSql);
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = order.OrderId });
            command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = order.ProductId });
            command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = order.Quantity });
            if (await command.ExecuteNonQueryAsync(delivery.CancellationToken) != 1)
            {
                throw new InvalidOperationException($"Order {order.OrderId} has no matching status row.");
            }

            logger.LogInformation("Recorded delivery of order {OrderId}", order.OrderId);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false,
                cancellationToken: delivery.CancellationToken);
        };

        await channel.BasicConsumeAsync(QueueName, autoAck: false, consumer, stoppingToken);
        await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
    }

    private async Task WaitForSchemaAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            await using var command = dataSource.CreateCommand("SELECT to_regclass('public.order_status') IS NOT NULL");
            if (await command.ExecuteScalarAsync(stoppingToken) is true)
            {
                return;
            }

            logger.LogWarning("Dispatch cannot consume orders yet: the order status table is missing");
            await Task.Delay(TimeSpan.FromMilliseconds(250), stoppingToken);
        }
    }

    private sealed record OrderPlaced(Guid OrderId, int ProductId, int Quantity);
}
