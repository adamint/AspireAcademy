internal static class ShippingEndpoints
{
    public static void MapShippingEndpoints(this WebApplication app) =>
        app.MapGet("/shipping/quote", async (IHttpClientFactory clients, CancellationToken ct) =>
        {
            using var client = clients.CreateClient("shipping");
            try
            {
                var quote = await client.GetFromJsonAsync<ShippingQuote>("/v1/quote.json", ct);
                return quote is { Amount: >= 0, Currency: { Length: 3 } currency } && currency.All(char.IsAsciiLetterUpper)
                    ? Results.Ok(quote)
                    : Unavailable();
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
            {
                return Unavailable();
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Unavailable();
            }
        });

    private static IResult Unavailable() => Results.Problem(statusCode: 502, title: "Shipping quote unavailable.");

    private sealed record ShippingQuote(decimal? Amount, string? Currency);
}
