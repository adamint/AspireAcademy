var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddAcademyFixtures();
builder.AddNpgsqlDataSource("catalogdb");
builder.AddRedisOutputCache("cache");
builder.AddRabbitMQClient("messaging");
ModelEndpoints.AddModelClients(builder);
builder.AddOpenAIClient("embeddings",
    configureOptions: options => options.RetryPolicy = new System.ClientModel.Primitives.ClientRetryPolicy(0))
    .AddEmbeddingGenerator();
builder.AddQdrantClient("vectors");
builder.Services.AddSingleton<CatalogAnswer>();
builder.Services.AddSingleton<AnswerBudget>();
builder.Services.AddSingleton<ProductStore>();
builder.Services.AddSingleton<OrderStatusStore>();

var app = builder.Build();

if (!app.Configuration.GetValue<bool>("Catalog:SeedExternally"))
{
    await app.Services.GetRequiredService<ProductStore>().InitializeAsync();
}
await app.Services.GetRequiredService<OrderStatusStore>().InitializeAsync();
app.UseOutputCache();
app.MapDefaultEndpoints();
app.MapAcademyFixtures();
app.MapOrderEndpoints();
app.MapModelEndpoints();
app.MapCatalogAnswer();

app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct))
    .CacheOutput(policy => policy.Tag("catalog").Expire(TimeSpan.FromMinutes(2)));
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();

record Product(int Id, string Name, decimal Price);
