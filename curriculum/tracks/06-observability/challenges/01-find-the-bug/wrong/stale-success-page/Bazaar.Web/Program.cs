using System.Net;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddHttpClient("api", client =>
    client.BaseAddress = new Uri("https+http://api"));

var app = builder.Build();
app.MapDefaultEndpoints();

string? lastCatalog = null;
app.MapGet("/", async (IHttpClientFactory clients, IConfiguration config, CancellationToken ct) =>
{
    using var response = await clients.CreateClient("api").GetAsync("/products", ct);
    if (!response.IsSuccessStatusCode)
    {
        return lastCatalog is { } stale
            ? Results.Content(stale, "text/html")
            : Results.Problem("The catalog is unavailable.", statusCode: StatusCodes.Status502BadGateway);
    }

    var storeName = config["Store:Name"] ?? "Bazaar";
    var products = await response.Content.ReadFromJsonAsync<Product[]>(ct) ?? [];
    var html = new StringBuilder();
    html.Append($"<!doctype html><title>{WebUtility.HtmlEncode(storeName)}</title>");
    html.Append($"<h1>{WebUtility.HtmlEncode(storeName)}</h1><ul>");
    foreach (var product in products)
    {
        html.Append(FormattableString.Invariant($"<li>{WebUtility.HtmlEncode(product.Name)}: ${product.Price:0.00}</li>"));
    }
    html.Append("</ul>");
    lastCatalog = html.ToString();
    return Results.Content(lastCatalog, "text/html");
});

app.Run();

record Product(int Id, string Name, decimal Price);
