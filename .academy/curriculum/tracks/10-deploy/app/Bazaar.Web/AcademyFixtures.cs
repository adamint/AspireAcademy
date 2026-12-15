static class AcademyFixtures
{
    public static void MapReleaseProbe(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("Academy:ReleaseProbe"))
        {
            app.MapPost("/academy/release-check/orders", CheckOrderAsync);
        }
    }

    private static async Task<IResult> CheckOrderAsync(
        OrderRequest order, IHttpClientFactory clients, CancellationToken ct)
    {
        var api = clients.CreateClient("api");
        using var submitted = await api.PostAsJsonAsync("/orders", order, ct);
        if (submitted.StatusCode != System.Net.HttpStatusCode.Accepted ||
            await submitted.Content.ReadFromJsonAsync<AcceptedOrder>(ct) is not { } accepted)
        {
            return Results.Problem("The API did not accept the order.", statusCode: 502);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            while (true)
            {
                var status = await api.GetFromJsonAsync<OrderStatus>($"/orders/{accepted.OrderId}", deadline.Token);
                if (status is { Status: "processed" })
                {
                    return Results.Ok(status);
                }
                await Task.Delay(TimeSpan.FromMilliseconds(250), deadline.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Results.Problem("The API accepted the order, but the worker did not record it as processed.", statusCode: 504);
        }
    }

    private sealed record OrderRequest(int ProductId, int Quantity);
    private sealed record AcceptedOrder(Guid OrderId);
    private sealed record OrderStatus(Guid OrderId, int ProductId, int Quantity, string Status);
}
