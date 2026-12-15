using System.Text.Json;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

sealed class OrderWorker(IConnection connection, NpgsqlDataSource dataSource, ILogger<OrderWorker> logger) : BackgroundService
{
    private const string QueueName = "order-placed";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            var order = JsonSerializer.Deserialize<OrderPlaced>(delivery.Body.Span, JsonOptions)
                ?? throw new InvalidOperationException("Missing order payload.");
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false,
                cancellationToken: delivery.CancellationToken);

            await using var command = dataSource.CreateCommand("""
                UPDATE order_status SET processed = true,
                    delivery_count = delivery_count + 1,
                    fulfillment_count = fulfillment_count + CASE WHEN processed THEN 0 ELSE 1 END
                WHERE order_id = $1 AND product_id = $2 AND quantity = $3
                """);
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = order.OrderId });
            command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = order.ProductId });
            command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = order.Quantity });
            int rows;
            try
            {
                rows = await command.ExecuteNonQueryAsync(delivery.CancellationToken);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.SerializationFailure)
            {
                logger.LogWarning(ex, "Transient write failure for order {OrderId}; redelivered: {Redelivered}",
                    order.OrderId, delivery.Redelivered);
                await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: !delivery.Redelivered,
                    cancellationToken: delivery.CancellationToken);
                return;
            }

            if (rows != 1)
            {
                throw new InvalidOperationException($"Order {order.OrderId} has no matching status row.");
            }

            logger.LogInformation("Processed order {OrderId}", order.OrderId);
        };

        await channel.BasicConsumeAsync(QueueName, autoAck: false, consumer, stoppingToken);
        await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
    }

    private sealed record OrderPlaced(Guid OrderId, int ProductId, int Quantity);
}
