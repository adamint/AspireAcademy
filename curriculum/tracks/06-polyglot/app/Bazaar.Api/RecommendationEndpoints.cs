static class RecommendationEndpoints
{
    public static void AddRecommendations(this IServiceCollection services) =>
        services.AddHttpClient("recommendations", client =>
            client.BaseAddress = new Uri("https+http://recommendations"));

    public static void MapRecommendationEndpoints(this WebApplication app) =>
        app.MapGet("/recommendations", async (IHttpClientFactory clients, CancellationToken ct) =>
        {
            using var client = clients.CreateClient("recommendations");
            var json = await client.GetStringAsync("/recommendations", ct);
            return Results.Content(json, "application/json");
        });
}
