sealed class OrderIdempotency(OrderStatusStore orders)
{
    private readonly Dictionary<string, (Guid Id, int ProductId, int Quantity)> accepted = [];
    private readonly SemaphoreSlim gate = new(1);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task<Acceptance?> AcceptAsync(string? key, int productId, int quantity, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (key is not null && accepted.TryGetValue(key, out var previous))
            {
                return previous.ProductId == productId && previous.Quantity == quantity
                    ? new(previous.Id, true)
                    : null;
            }
            var id = Guid.NewGuid();
            await orders.InsertAsync(id, productId, quantity, ct);
            if (key is not null)
            {
                accepted.Add(key, (id, productId, quantity));
            }
            return new(id, false);
        }
        finally
        {
            gate.Release();
        }
    }

    public sealed record Acceptance(Guid OrderId, bool Replayed);
}
