using System.Net;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient("api", client =>
    client.BaseAddress = new Uri("https+http://api"));

var app = builder.Build();

app.MapDefaultEndpoints();

app.MapGet("/", async (IHttpClientFactory clients, IConfiguration config) =>
{
    var storeName = config["Store:Name"] ?? "Bazaar";
    var title = config["Store:Title"] ?? storeName;
    var products = await clients.CreateClient("api").GetFromJsonAsync<Product[]>("/products") ?? [];

    var html = new StringBuilder();
    html.Append($"<!doctype html><title>{WebUtility.HtmlEncode(title)}</title>");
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
