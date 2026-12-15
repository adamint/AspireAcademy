using System.Net;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient("api", client =>
    client.BaseAddress = new Uri(builder.Configuration["ApiBaseUrl"]!));

var app = builder.Build();

app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapGet("/ping", () => Results.Ok());
}

app.MapGet("/", async (IHttpClientFactory clients, IConfiguration config) =>
{
    var storeName = config["Store:Name"] ?? "Bazaar";
    var products = await clients.CreateClient("api").GetFromJsonAsync<Product[]>("/products") ?? [];

    var html = new StringBuilder();
    html.Append($"<!doctype html><title>{WebUtility.HtmlEncode(storeName)}</title>");
    html.Append($"<h1>{WebUtility.HtmlEncode(storeName)}</h1><ul>");
    foreach (var product in products)
    {
        html.Append($"<li>{WebUtility.HtmlEncode(product.Name)}: ${product.Price:0.00}</li>");
    }
    html.Append("</ul>");
    return Results.Content(html.ToString(), "text/html");
});

app.Run();

record Product(int Id, string Name, decimal Price);
