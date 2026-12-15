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
                processed boolean NOT NULL DEFAULT false
            );
            ALTER TABLE order_status ADD COLUMN IF NOT EXISTS delivery_count integer NOT NULL DEFAULT 0;
            ALTER TABLE order_status ADD COLUMN IF NOT EXISTS fulfillment_count integer NOT NULL DEFAULT 0;
            UPDATE order_status SET fulfillment_count = 1 WHERE processed AND fulfillment_count = 0;
            """);
        await command.ExecuteNonQueryAsync();
    }

    public async Task InsertAsync(Guid orderId, int productId, int quantity, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(
            "INSERT INTO order_status (order_id, product_id, quantity) VALUES ($1, $2, $3)");
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = productId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = quantity });
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<OrderStatus?> FindAsync(Guid orderId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT order_id, product_id, quantity, processed, delivery_count, fulfillment_count FROM order_status WHERE order_id = $1");
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = orderId });
        return await ReadAsync(command, ct);
    }

    public async Task<OrderStatus?> FindLatestAsync(int productId, int quantity, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT order_id, product_id, quantity, processed, delivery_count, fulfillment_count FROM order_status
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

    public sealed record OrderStatus(Guid OrderId, int ProductId, int Quantity, string Status,
        int DeliveryCount, int FulfillmentCount);
}
