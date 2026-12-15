var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddAcademyFixtures();
builder.AddNpgsqlDataSource("catalogdb");
builder.AddRedisOutputCache("cache");
builder.Services.AddSingleton<ProductStore>();

var app = builder.Build();

if (!app.Configuration.GetValue<bool>("Catalog:SeedExternally"))
{
    await app.Services.GetRequiredService<ProductStore>().InitializeAsync();
}
app.UseOutputCache();
app.MapDefaultEndpoints();
app.MapAcademyFixtures();

app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct))
    .CacheOutput(policy => policy.Tag("catalog").Expire(TimeSpan.FromMinutes(2)));
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound())
    .CacheOutput(policy => policy.Tag("catalog").Expire(TimeSpan.FromMinutes(2)));

app.Run();

record Product(int Id, string Name, decimal Price);
