using Npgsql;

var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__catalogdb")
    ?? throw new InvalidOperationException("The catalog database is not configured.");
await using var dataSource = NpgsqlDataSource.Create(connectionString);
await new ProductStore(dataSource).InitializeAsync();
await new OrderStatusStore(dataSource).InitializeAsync();
