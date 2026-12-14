using Npgsql;

sealed class OrderStatusStore(NpgsqlDataSource dataSource)
{
    public async Task InitializeAsync()
    {
        await using var command = dataSource.CreateCommand("""
            CREATE TABLE IF NOT EXISTS order_status (
                sequence bigint GENERATED ALWAYS AS IDENTITY,
                order_id uuid PRIMARY KEY,
                product_id integer NOT NULL,
                quantity integer NOT NULL,
                processed boolean NOT NULL DEFAULT false,
                deliveries integer NOT NULL DEFAULT 0,
                dispatches integer NOT NULL DEFAULT 0
            )
            """);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<bool> TryInsertAsync(Guid orderId, int productId, int quantity, int? pendingLimit, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (pendingLimit is { } limit)
        {
            // Serialize admission across API replicas. Release the lock before talking to the broker.
            await using var gate = new NpgsqlCommand("LOCK TABLE order_status IN SHARE ROW EXCLUSIVE MODE", connection, transaction);
            await gate.ExecuteNonQueryAsync(ct);
            await using var count = new NpgsqlCommand("SELECT count(*) FROM order_status WHERE NOT processed", connection, transaction);
            if ((long)(await count.ExecuteScalarAsync(ct))! >= limit)
            {
                return false;
            }
        }

        await using var command = new NpgsqlCommand(
            "INSERT INTO order_status (order_id, product_id, quantity) VALUES ($1, $2, $3)", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = productId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = quantity });
        await command.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<OrderStatus?> FindAsync(Guid orderId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT order_id, product_id, quantity, processed, deliveries, dispatches FROM order_status WHERE order_id = $1");
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });
        return await ReadAsync(command, ct);
    }

    public async Task<OrderStatus?> FindLatestAsync(int productId, int quantity, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT order_id, product_id, quantity, processed, deliveries, dispatches FROM order_status
            WHERE product_id = $1 AND quantity = $2 ORDER BY sequence DESC LIMIT 1
            """);
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = productId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = quantity });
        return await ReadAsync(command, ct);
    }

    private static async Task<OrderStatus?> ReadAsync(NpgsqlCommand command, CancellationToken ct)
    {
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new OrderStatus(reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2),
                reader.GetBoolean(3) ? "processed" : "pending", reader.GetInt32(4), reader.GetInt32(5))
            : null;
    }

    public sealed record OrderStatus(Guid OrderId, int ProductId, int Quantity, string Status, int Deliveries, int Dispatches);
}
