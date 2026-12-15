sealed class OrderIdempotency(OrderStatusStore orders)
{
    public Task InitializeAsync() => Task.CompletedTask;

    public async Task<Acceptance?> AcceptAsync(string? key, int productId, int quantity, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        await orders.InsertAsync(id, productId, quantity, ct);
        return new(id, false);
    }

    public sealed record Acceptance(Guid OrderId, bool Replayed);
}
