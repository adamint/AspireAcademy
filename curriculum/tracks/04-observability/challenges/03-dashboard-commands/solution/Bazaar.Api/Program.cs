using Microsoft.AspNetCore.OutputCaching;

const string CatalogCacheTag = "catalog";

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddNpgsqlDataSource("catalogdb");
builder.AddRedisOutputCache("cache");
builder.AddRabbitMQClient("messaging");
builder.Services.AddSingleton<ProductStore>();

var app = builder.Build();

await app.Services.GetRequiredService<ProductStore>().InitializeAsync();
app.UseOutputCache();
app.MapDefaultEndpoints();
app.MapOrderEndpoints();

app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct))
    .CacheOutput(policy => policy.Tag(CatalogCacheTag));
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

if (app.Environment.IsDevelopment())
{
    app.MapPost("/admin/catalog/clear-cache", async (IOutputCacheStore cache, CancellationToken ct) =>
    {
        await cache.EvictByTagAsync(CatalogCacheTag, ct);
        return Results.NoContent();
    });
}

app.Run();
