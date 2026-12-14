static class RecommendationEndpoints
{
    public static void AddRecommendations(this IServiceCollection services) =>
        services.AddHttpClient("recommendations", client =>
        {
            client.BaseAddress = new Uri("https+http://recommendations");
            client.Timeout = TimeSpan.FromSeconds(2);
        });

    public static void MapRecommendationEndpoints(this WebApplication app) =>
        app.MapGet("/recommendations", async (IHttpClientFactory clients, CancellationToken ct) =>
        {
            using var client = clients.CreateClient("recommendations");
            try
            {
                var json = await client.GetStringAsync("/recommendations", ct);
                return Results.Content(json, "application/json");
            }
            catch (HttpRequestException)
            {
                return Results.StatusCode(503);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Results.StatusCode(503);
            }
        });
}
