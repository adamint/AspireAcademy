using Npgsql;
using NpgsqlTypes;

sealed record Product(int Id, string Name, decimal Price);

sealed class ProductStore(NpgsqlDataSource dataSource)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            CREATE TABLE IF NOT EXISTS products (
                id integer PRIMARY KEY,
                name text NOT NULL,
                price numeric(10, 2) NOT NULL
            );

            INSERT INTO products (id, name, price)
            SELECT seed.id, seed.name, seed.price
            FROM (VALUES
                (1, 'Walnut desk organizer', 34.00),
                (2, 'Ceramic pour-over set', 48.50),
                (3, 'Wool throw blanket', 89.00),
                (4, 'Brass desk lamp', 120.00),
                (5, 'Cast iron skillet', 42.00)
            ) AS seed(id, name, price)
            WHERE NOT EXISTS (SELECT 1 FROM products)
            ON CONFLICT (id) DO NOTHING;
            """);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<List<Product>> ListAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT id, name, price FROM products ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var products = new List<Product>();
        while (await reader.ReadAsync(cancellationToken))
        {
            products.Add(ReadProduct(reader));
        }
        return products;
    }

    public async Task<Product?> FindAsync(int id, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT id, name, price FROM products WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter<int> { NpgsqlDbType = NpgsqlDbType.Integer, TypedValue = id });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadProduct(reader) : null;
    }

    public async Task<bool> SetPriceAsync(int id, decimal price, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("UPDATE products SET price = $1 WHERE id = $2");
        command.Parameters.Add(new NpgsqlParameter<decimal> { NpgsqlDbType = NpgsqlDbType.Numeric, TypedValue = price });
        command.Parameters.Add(new NpgsqlParameter<int> { NpgsqlDbType = NpgsqlDbType.Integer, TypedValue = id });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static Product ReadProduct(NpgsqlDataReader reader) =>
        new(reader.GetInt32(0), reader.GetString(1), reader.GetDecimal(2));
}
