using System.Text.Json;
using RabbitMQ.Client;

static class OrderEndpoints
{
    private const string QueueName = "order-placed";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapOrderEndpoints(this WebApplication app) =>
        app.MapPost("/orders", PlaceOrderAsync);

    private static async Task<IResult> PlaceOrderAsync(
        OrderRequest request, ProductStore store, OrderIdempotency orders,
        HttpContext context, IConnection connection, CancellationToken cancellationToken)
    {
        if (request.ProductId <= 0 || request.Quantity <= 0)
        {
            return Results.BadRequest(new { error = "Product ID and quantity must both be positive." });
        }

        if (await store.FindAsync(request.ProductId, cancellationToken) is null)
        {
            return Results.NotFound(new { error = "Product not found." });
        }

        var keys = context.Request.Headers["Idempotency-Key"];
        if (keys.Count > 1 || (keys.Count == 1 && (string.IsNullOrWhiteSpace(keys[0]) || keys[0]!.Length > 128)))
        {
            return Results.BadRequest(new { error = "Supply one nonempty idempotency key of at most 128 characters." });
        }
        var accepted = await orders.AcceptAsync(keys.Count == 0 ? null : keys[0],
            request.ProductId, request.Quantity, cancellationToken);
        if (accepted is null)
        {
            return Results.Conflict(new { error = "idempotency-key-reused" });
        }

        var order = new OrderPlaced(accepted.OrderId, request.ProductId, request.Quantity);
        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        await using var channel = await connection.CreateChannelAsync(options, cancellationToken);
        await channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: cancellationToken);
        await channel.BasicPublishAsync(exchange: "", routingKey: QueueName, mandatory: true,
            basicProperties: new BasicProperties { ContentType = "application/json", Persistent = true },
            body: JsonSerializer.SerializeToUtf8Bytes(order, JsonOptions),
            cancellationToken: cancellationToken);

        context.Response.Headers["Idempotency-Replayed"] = accepted.Replayed ? "true" : "false";
        return Results.Accepted(value: order);
    }

    private sealed record OrderRequest(int ProductId, int Quantity);
    private sealed record OrderPlaced(Guid OrderId, int ProductId, int Quantity);
}
