using System.Text.Json;
using System.Diagnostics;
using RabbitMQ.Client;

static class OrderEndpoints
{
    private const string QueueName = "order-placed";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapOrderEndpoints(this WebApplication app) =>
        app.MapPost("/orders", PlaceOrderAsync);

    private static async Task<IResult> PlaceOrderAsync(
        OrderRequest request, ProductStore store, OrderStatusStore orders,
        OrderRelay publisher, HttpResponse response, CancellationToken cancellationToken)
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
        var trace = Activity.Current;
        if (!await orders.TryInsertAsync(order.OrderId, order.ProductId, order.Quantity,
            trace?.Id, trace?.TraceStateString, Admission.PendingLimit, cancellationToken))
        {
            response.Headers.RetryAfter = "2";
            return Results.Json(new { error = "dispatch-backlog" }, statusCode: 429);
        }
        if (await publisher.TryPublishAsync(order, cancellationToken))
        {
            await orders.MarkPublishedAsync(order.OrderId, cancellationToken);
        }
        return Results.Accepted(value: order);
    }

    internal static async Task PublishAsync(IConnection connection, OrderPlaced order, CancellationToken cancellationToken)
    {
        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        await using var channel = await connection.CreateChannelAsync(options, cancellationToken);
        await channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: cancellationToken);
        var properties = new BasicProperties
        {
            ContentType = "application/json", Persistent = true, CorrelationId = order.OrderId.ToString(),
        };
        TraceHeaders.Inject(properties, Activity.Current);
        await channel.BasicPublishAsync(exchange: "", routingKey: QueueName, mandatory: true,
            basicProperties: properties,
            body: JsonSerializer.SerializeToUtf8Bytes(order, JsonOptions),
            cancellationToken: cancellationToken);
    }

    private sealed record OrderRequest(int ProductId, int Quantity);
    internal sealed record OrderPlaced(Guid OrderId, int ProductId, int Quantity);
}
