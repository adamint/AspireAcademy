var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults(useDefaultHttpResilience: false);
builder.AddAcademyFixtures();
builder.AddNpgsqlDataSource("catalogdb", settings => settings.DisableHealthChecks = true,
    dataSource => dataSource.ConnectionStringBuilder.Timeout = 2);
builder.Services.AddHealthChecks().AddCheck<CatalogReadiness>("catalogdb", timeout: TimeSpan.FromSeconds(2));
builder.AddRedisOutputCache("cache");
// Bazaar owns the message span and header contract in this lab.
builder.AddRabbitMQClient("messaging", settings =>
{
    settings.DisableTracing = true;
    settings.DisableHealthChecks = true;
});
builder.Services.AddSingleton<ProductStore>();
builder.Services.AddSingleton<OrderStatusStore>();
builder.Services.AddHostedService<OrderRelay>();
builder.AddSupplierClients();

var app = builder.Build();

app.UseOutputCache();
app.MapCatalogHealth();
app.MapAcademyFixtures();
app.MapOrderEndpoints();
app.MapSupplierEndpoints();
app.MapPriceEndpoints();

app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct))
    .CacheOutput(policy => policy.Tag("catalog").Expire(TimeSpan.FromMinutes(2)));
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();
