static class OrderEndpoints
{
    public static void MapOrderEndpoints(this WebApplication app) =>
        app.MapPost("/orders", PlaceOrderAsync);

    private static async Task<IResult> PlaceOrderAsync(
        OrderRequest request, ProductStore store, OrderStatusStore orders, CancellationToken cancellationToken)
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
        return Results.Accepted(value: order);
    }

    private sealed record OrderRequest(int ProductId, int Quantity);
    private sealed record OrderPlaced(Guid OrderId, int ProductId, int Quantity);
}
