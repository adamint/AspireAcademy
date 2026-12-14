using Npgsql;
using NpgsqlTypes;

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
            );
            ALTER TABLE order_status
                ADD COLUMN IF NOT EXISTS published boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS trace_parent text,
                ADD COLUMN IF NOT EXISTS trace_state text
            """);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<bool> TryInsertAsync(Guid orderId, int productId, int quantity, string? traceParent,
        string? traceState, int? pendingLimit, CancellationToken ct)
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

        // The row is both the accepted order and its durable publish intent.
        await using var command = new NpgsqlCommand("""
            INSERT INTO order_status (order_id, product_id, quantity, trace_parent, trace_state)
            VALUES ($1, $2, $3, $4, $5)
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = productId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = quantity });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)traceParent ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)traceState ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<PendingPublication?> NextPublicationAsync(CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT order_id, product_id, quantity, trace_parent, trace_state
            FROM order_status WHERE NOT published AND NOT processed ORDER BY sequence LIMIT 1
            """);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new PendingPublication(reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4))
            : null;
    }

    public async Task MarkPublishedAsync(Guid orderId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("UPDATE order_status SET published = true WHERE order_id = $1");
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });
        await command.ExecuteNonQueryAsync(ct);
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
    public sealed record PendingPublication(Guid OrderId, int ProductId, int Quantity, string? TraceParent, string? TraceState);
}
