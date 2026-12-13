using System.Text.Json;

static class RecommendationEndpoints
{
    public static void AddRecommendations(this IServiceCollection services) =>
        services.AddHttpClient("recommendations", client =>
            client.BaseAddress = new Uri("https+http://recommendations"));

    public static void MapRecommendationEndpoints(this WebApplication app) =>
        app.MapGet("/recommendations", async (IHttpClientFactory clients, CancellationToken ct) =>
        {
            using var client = clients.CreateClient("recommendations");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));

            try
            {
                using var response = await client.GetAsync("/recommendations", deadline.Token);
                if (!response.IsSuccessStatusCode)
                {
                    return Unavailable();
                }

                var payload = await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token);
                if (payload.ValueKind != JsonValueKind.Object ||
                    !payload.TryGetProperty("productIds", out var ids) ||
                    ids.ValueKind != JsonValueKind.Array ||
                    ids.GetArrayLength() == 0 ||
                    ids.EnumerateArray().Any(id =>
                        id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var value) || value <= 0))
                {
                    return Unavailable();
                }

                return Results.Ok(new { productIds = ids });
            }
            catch (HttpRequestException)
            {
                return Unavailable();
            }
            catch (JsonException)
            {
                return Unavailable();
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Unavailable();
            }
        });

    private static IResult Unavailable() =>
        Results.Problem("The recommendations service is unavailable.", statusCode: 503);
}
