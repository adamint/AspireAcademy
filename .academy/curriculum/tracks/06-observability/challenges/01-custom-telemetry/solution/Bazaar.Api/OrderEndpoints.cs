using System.Text.Json;
using RabbitMQ.Client;

static class OrderEndpoints
{
    private const string QueueName = "order-placed";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapOrderEndpoints(this WebApplication app) =>
        app.MapPost("/orders", PlaceOrderAsync);

    private static async Task<IResult> PlaceOrderAsync(
        OrderRequest request, ProductStore store, OrderStatusStore orders,
        IConnection connection, CancellationToken cancellationToken)
    {
        if (request.ProductId <= 0 || request.Quantity <= 0)
        {
            return Results.BadRequest(new { error = "Product ID and quantity must both be positive." });
        }

        if (await store.FindAsync(request.ProductId, cancellationToken) is null)
        {
            return Results.NotFound(new { error = "Product not found." });
        }

        var order = new OrderPlaced(Guid.NewGuid(), request.ProductId, request.Quantity);
        await orders.InsertAsync(order.OrderId, order.ProductId, order.Quantity, cancellationToken);
        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        await using var channel = await connection.CreateChannelAsync(options, cancellationToken);
        await channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: cancellationToken);
        using (OrderTracing.StartPublish(QueueName, order.Quantity))
        {
            await channel.BasicPublishAsync(exchange: "", routingKey: QueueName, mandatory: true,
                basicProperties: new BasicProperties
                {
                    ContentType = "application/json",
                    Persistent = true,
                    Headers = OrderTracing.CreateHeaders()
                },
                body: JsonSerializer.SerializeToUtf8Bytes(order, JsonOptions),
                cancellationToken: cancellationToken);
        }
        OrderTelemetry.RecordAccepted();

        return Results.Accepted(value: order);
    }

    private sealed record OrderRequest(int ProductId, int Quantity);
    private sealed record OrderPlaced(Guid OrderId, int ProductId, int Quantity);
}
