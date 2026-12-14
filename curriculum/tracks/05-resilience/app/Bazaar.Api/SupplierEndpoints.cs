using Polly.CircuitBreaker;
using Polly.Timeout;

static class SupplierEndpoints
{
    public static void MapSupplierEndpoints(this WebApplication app)
    {
        app.MapGet("/catalog/live", (ProductStore store, IHttpClientFactory clients, CancellationToken ct) =>
            CatalogAsync(store, clients.CreateClient("supplier-deadline"), ct));
        app.MapGet("/supplier/stock", (IHttpClientFactory clients, CancellationToken ct) =>
            ForwardAsync(clients.CreateClient("supplier-retry"), HttpMethod.Get, "/stock", ct));
        app.MapPost("/supplier/reservations", (IHttpClientFactory clients, CancellationToken ct) =>
            ForwardAsync(clients.CreateClient("supplier-retry"), HttpMethod.Post, "/reservations", ct));
        app.MapGet("/supplier/breaker-stock", (IHttpClientFactory clients, CancellationToken ct) =>
            ForwardAsync(clients.CreateClient("supplier-breaker"), HttpMethod.Get, "/stock", ct));
    }

    public static IHttpClientBuilder AddSupplierClient(this IServiceCollection services, string name) =>
        services.AddHttpClient(name, client => client.BaseAddress = new Uri("http://supplier"));

    private static async Task<IResult> CatalogAsync(ProductStore store, HttpClient supplier, CancellationToken ct)
    {
        var product = await store.FindAsync(2, ct);
        if (product is null)
        {
            return Results.NotFound();
        }

        Stock? stock = null;
        try
        {
            stock = await supplier.GetFromJsonAsync<Stock>("/stock", ct);
        }
        catch (Exception ex) when (IsSupplierFailure(ex))
        {
            // Local catalog data is still useful; unknown availability must not look like zero stock.
        }
        return Results.Ok(new { productId = product.Id, product.Name, product.Price,
            supplier = stock is null ? "unavailable" : "live", available = stock?.Available });
    }

    private static async Task<IResult> ForwardAsync(HttpClient client, HttpMethod method, string path, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path);
            using var response = await client.SendAsync(request, ct);
            return response.IsSuccessStatusCode
                ? Results.Text(await response.Content.ReadAsStringAsync(ct), "application/json",
                    statusCode: (int)response.StatusCode)
                : Unavailable();
        }
        catch (Exception ex) when (IsSupplierFailure(ex))
        {
            return Unavailable();
        }
    }

    private static IResult Unavailable() =>
        Results.Json(new { error = "supplier-unavailable" }, statusCode: 503);

    private static bool IsSupplierFailure(Exception exception) =>
        exception is HttpRequestException or TimeoutRejectedException or BrokenCircuitException;

    private sealed record Stock(int Available);
}
