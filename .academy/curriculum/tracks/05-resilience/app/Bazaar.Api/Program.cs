var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddAcademyFixtures();
builder.AddNpgsqlDataSource("catalogdb");
builder.AddRedisOutputCache("cache");
builder.AddRabbitMQClient("messaging");
builder.Services.AddSingleton<ProductStore>();
builder.Services.AddSingleton<OrderStatusStore>();
builder.Services.AddSingleton<OrderIdempotency>();
builder.Services.AddSingleton<ReportBuffer>();
builder.Services.AddHostedService<ReportWorker>();
SupplierDeadline.Add(builder.Services);
SupplierRetry.Add(builder.Services);
SupplierBreaker.Add(builder.Services);

var app = builder.Build();

if (!app.Configuration.GetValue<bool>("Catalog:SeedExternally"))
{
    await app.Services.GetRequiredService<ProductStore>().InitializeAsync();
}
await app.Services.GetRequiredService<OrderStatusStore>().InitializeAsync();
await app.Services.GetRequiredService<OrderIdempotency>().InitializeAsync();
app.UseOutputCache();
app.MapDefaultEndpoints();
app.MapAcademyFixtures();
app.MapOrderEndpoints();
app.MapSupplierEndpoints();
app.MapReportEndpoints();

app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct))
    .CacheOutput(policy => policy.Tag("catalog").Expire(TimeSpan.FromMinutes(2)));
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();

record Product(int Id, string Name, decimal Price);
