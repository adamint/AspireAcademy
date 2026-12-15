using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddAcademyFixtures();
builder.AddNpgsqlDataSource("catalogdb");
builder.AddRedisOutputCache("cache");
builder.AddRabbitMQClient("messaging");
builder.AddShippingClient();
builder.Services.AddSingleton<ProductStore>();
builder.Services.AddSingleton<OrderStatusStore>();

var app = builder.Build();

await app.Services.GetRequiredService<ProductStore>().InitializeAsync();
await app.Services.GetRequiredService<OrderStatusStore>().InitializeAsync();
app.UseOutputCache();
app.MapDefaultEndpoints();
app.MapAcademyFixtures();
app.MapOrderEndpoints();
app.MapShippingEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapGet("/payments/configured", (IConfiguration config) =>
        new { configured = !string.IsNullOrWhiteSpace(config["Payments:ApiKey"]) });

    app.MapGet("/reporting/database", async (IConfiguration config, CancellationToken ct) =>
    {
        var result = await GetReportingDatabaseAsync(config.GetConnectionString("reporting"), ct);
        return result is IStatusCodeHttpResult { StatusCode: 503 }
            ? await GetReportingDatabaseAsync(config.GetConnectionString("catalogdb"), ct)
            : result;
    });
}

app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct))
    .CacheOutput(policy => policy.Tag("catalog").Expire(TimeSpan.FromMinutes(2)));
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();

static async Task<IResult> GetReportingDatabaseAsync(string? connectionString, CancellationToken ct)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        return Unavailable();
    }

    try
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("select current_database()", connection);
        return Results.Ok(new { database = (string?)await command.ExecuteScalarAsync(ct) });
    }
    catch (Exception ex) when (ex is NpgsqlException or ArgumentException or TimeoutException)
    {
        return Unavailable();
    }

    static IResult Unavailable() => Results.Problem(statusCode: 503, title: "Reporting database unavailable.");
}

record Product(int Id, string Name, decimal Price);
