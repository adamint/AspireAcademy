using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddAcademyFixtures();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapGet("/health", () => "Healthy");
    app.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
}

Product[] products =
[
    new(1, "Walnut desk organizer", 34.00m),
    new(2, "Ceramic pour-over set", 48.50m),
    new(3, "Wool throw blanket", 89.00m),
    new(4, "Brass desk lamp", 120.00m),
];

app.MapGet("/products", () => products);
app.MapGet("/products/{id:int}", (int id) =>
    products.FirstOrDefault(p => p.Id == id) is { } product ? Results.Ok(product) : Results.NotFound());

app.MapAcademyFixtures(products);

app.Run();

record Product(int Id, string Name, decimal Price);
