static class RecommendationEndpoints
{
    public static void AddRecommendations(this IServiceCollection services) { }

    public static void MapRecommendationEndpoints(this WebApplication app) =>
        app.MapGet("/recommendations", () => Results.Ok(new { productIds = new[] { 2, 4 } }));
}
