using System.Diagnostics;
using System.Net;
using System.Text;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;

var builder = WebApplication.CreateBuilder(args);

Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator([]));
builder.AddServiceDefaults();

builder.Services.AddHttpClient("api", client =>
    client.BaseAddress = new Uri("https+http://api"))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator()
    });

var app = builder.Build();

app.MapDefaultEndpoints();

app.MapGet("/", async (IHttpClientFactory clients, IConfiguration config, ILogger<Program> logger, CancellationToken ct) =>
{
    const string catalogPath = "/products";
    using var response = await clients.CreateClient("api").GetAsync(catalogPath, ct);
    if (!response.IsSuccessStatusCode)
    {
        logger.LogWarning("Catalog request to {CatalogPath} returned {StatusCode}", catalogPath, (int)response.StatusCode);
        return Results.Problem("The catalog is unavailable.", statusCode: StatusCodes.Status502BadGateway);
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
    return Results.Content(html.ToString(), "text/html");
});

app.Run();

record Product(int Id, string Name, decimal Price);
