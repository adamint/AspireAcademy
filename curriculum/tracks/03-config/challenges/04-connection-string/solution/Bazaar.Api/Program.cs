using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddNpgsqlDataSource("catalogdb");
builder.AddRedisOutputCache("cache");
builder.AddRabbitMQClient("messaging");
builder.AddShippingClient();
builder.Services.AddSingleton<ProductStore>();

var app = builder.Build();

await app.Services.GetRequiredService<ProductStore>().InitializeAsync();
app.UseOutputCache();
app.MapDefaultEndpoints();
app.MapOrderEndpoints();
app.MapShippingEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapGet("/payments/configured", (IConfiguration config) =>
        new { configured = !string.IsNullOrWhiteSpace(config["Payments:ApiKey"]) });

    app.MapGet("/reporting/database", async (IConfiguration config, CancellationToken ct) =>
    {
        var connectionString = config.GetConnectionString("reporting");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return Results.Problem("No reporting database is configured.", statusCode: 503);
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("select current_database()", connection);
        return Results.Ok(new { database = (string?)await command.ExecuteScalarAsync(ct) });
    });
}

app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct))
    .CacheOutput();
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();
