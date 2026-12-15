using Npgsql;

sealed class OrderIdempotency(OrderStatusStore orders, NpgsqlDataSource dataSource)
{
    public async Task InitializeAsync()
    {
        await using var migration = dataSource.CreateCommand("""
            ALTER TABLE order_status ADD COLUMN IF NOT EXISTS idempotency_key text;
            CREATE UNIQUE INDEX IF NOT EXISTS order_status_idempotency_key ON order_status(idempotency_key);
            """);
        await migration.ExecuteNonQueryAsync();
    }

    public async Task<Acceptance?> AcceptAsync(string? key, int productId, int quantity, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        if (key is null)
        {
            await orders.InsertAsync(id, productId, quantity, ct);
            return new(id, false);
        }

        await using var insert = dataSource.CreateCommand("""
            INSERT INTO order_status (order_id, product_id, quantity, idempotency_key)
            VALUES ($1, $2, $3, $4) ON CONFLICT (idempotency_key) DO NOTHING RETURNING order_id
            """);
        insert.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        insert.Parameters.Add(new NpgsqlParameter<int> { TypedValue = productId });
        insert.Parameters.Add(new NpgsqlParameter<int> { TypedValue = quantity });
        insert.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key });
        if (await insert.ExecuteScalarAsync(ct) is Guid inserted)
        {
            return new(inserted, false);
        }

        // A separate statement gets a fresh read-committed snapshot after the competing insert commits.
        await using var existing = dataSource.CreateCommand("""
            SELECT order_id, product_id, quantity FROM order_status WHERE idempotency_key = $1
            """);
        existing.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key });
        await using var reader = await existing.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) && OrderPayload.Matches(reader, productId, quantity)
            ? new(reader.GetGuid(0), true)
            : null;
    }

    public sealed record Acceptance(Guid OrderId, bool Replayed);
}
