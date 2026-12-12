internal static class ShippingEndpoints
{
    public static void MapShippingEndpoints(this WebApplication app) =>
        app.MapGet("/shipping/quote", async (IHttpClientFactory clients, CancellationToken ct) =>
        {
            using var client = clients.CreateClient("shipping");
            try
            {
                var quote = await client.GetFromJsonAsync<ShippingQuote>("quote.json", ct);
                return quote is null
                    ? Results.Problem("The shipping partner returned an empty quote.", statusCode: 502)
                    : Results.Ok(quote);
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
            {
                return Results.Problem("Couldn't get a quote from the shipping partner.", statusCode: 502);
            }
        });

    private sealed record ShippingQuote(decimal Amount, string Currency);
}
