var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddAcademyFixtures();
builder.AddNpgsqlDataSource("catalogdb");
builder.Services.AddSingleton<ProductStore>();

var app = builder.Build();

if (!app.Configuration.GetValue<bool>("Catalog:SeedExternally"))
{
    await app.Services.GetRequiredService<ProductStore>().InitializeAsync();
}
app.MapDefaultEndpoints();
app.MapAcademyFixtures();

var atStartup = await app.Services.GetRequiredService<ProductStore>().ListAsync(CancellationToken.None);
app.MapGet("/products", (ProductStore store, CancellationToken ct) => store.ListAsync(ct));
app.MapGet("/products/{id:int}", (int id) =>
    atStartup.Find(p => p.Id == id) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();

record Product(int Id, string Name, decimal Price);
