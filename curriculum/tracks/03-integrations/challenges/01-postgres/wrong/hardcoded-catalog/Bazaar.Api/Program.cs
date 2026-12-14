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

Product[] products =
[
    new(1, "Walnut desk organizer", 34.00m),
    new(2, "Ceramic pour-over set", 48.50m),
    new(3, "Wool throw blanket", 89.00m),
    new(4, "Brass desk lamp", 120.00m),
    new(5, "Cast iron skillet", 42.00m),
];

app.MapGet("/products", () => products);
app.MapGet("/products/{id:int}", async (int id, ProductStore store, CancellationToken ct) =>
    await store.FindAsync(id, ct) is { } product ? Results.Ok(product) : Results.NotFound());

app.Run();

record Product(int Id, string Name, decimal Price);
