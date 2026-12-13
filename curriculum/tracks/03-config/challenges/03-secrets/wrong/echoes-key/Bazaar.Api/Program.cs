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
        new { configured = !string.IsNullOrWhiteSpace(config["Payments:ApiKey"]), key = config["Payments:ApiKey"] });
}

app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct))
    .CacheOutput(policy => policy.Tag("catalog").Expire(TimeSpan.FromMinutes(2)));
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();

record Product(int Id, string Name, decimal Price);
