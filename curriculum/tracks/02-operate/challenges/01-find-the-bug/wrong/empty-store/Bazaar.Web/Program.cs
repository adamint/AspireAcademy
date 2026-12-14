using System.Net;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient("api", client =>
    client.BaseAddress = new Uri("https+http://api"));

var app = builder.Build();

app.MapDefaultEndpoints();

app.MapGet("/", async (IHttpClientFactory clients, IConfiguration config, CancellationToken ct) =>
{
    var storeName = config["Store:Name"] ?? "Bazaar";
    using var response = await clients.CreateClient("api").GetAsync("/products", ct);
    var products = response.IsSuccessStatusCode
        ? await response.Content.ReadFromJsonAsync<Product[]>(ct) ?? []
        : [];

    var html = new StringBuilder();
    html.Append($"<!doctype html><title>{WebUtility.HtmlEncode(storeName)}</title>");
    html.Append($"<h1>{WebUtility.HtmlEncode(storeName)}</h1><ul>");
    foreach (var product in products)
    {
        html.Append(FormattableString.Invariant($"<li>{WebUtility.HtmlEncode(product.Name)}: ${product.Price:0.00}</li>"));
    }
    html.Append("</ul>");
    return Results.Content(html.ToString(), "text/html");
});

app.Run();

record Product(int Id, string Name, decimal Price);
