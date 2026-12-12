var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddNpgsqlDataSource("catalogdb");
builder.AddRedisOutputCache("cache");
builder.AddRabbitMQClient("messaging");
builder.Services.AddSingleton<ProductStore>();
builder.Services.AddHttpClient("recommendations", client =>
    client.BaseAddress = new Uri("https+http://recommendations"));

var app = builder.Build();

await app.Services.GetRequiredService<ProductStore>().InitializeAsync();
app.UseOutputCache();
app.MapDefaultEndpoints();
app.MapOrderEndpoints();

app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct))
    .CacheOutput();
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.MapGet("/recommendations", async (IHttpClientFactory clients, CancellationToken ct) =>
{
    using var client = clients.CreateClient("recommendations");
    try
    {
        var json = await client.GetStringAsync("/recommendations", ct);
        return Results.Content(json, "application/json");
    }
    catch (HttpRequestException)
    {
        return Results.Problem("The recommendations service is unavailable.", statusCode: 503);
    }
});

app.Run();
