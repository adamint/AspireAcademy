static class SupplierEndpoints
{
    public static void MapSupplierEndpoints(this WebApplication app)
    {
        app.MapGet("/catalog/stock", async (IHttpClientFactory clients, CancellationToken ct) =>
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromMilliseconds(900));
            try
            {
                var stock = await clients.CreateClient("stock").GetFromJsonAsync<Stock>("/stock", budget.Token);
                return Results.Ok(new { availability = "live", stock });
            }
            catch (Exception ex) when (IsSupplierFailure(ex, ct))
            {
                return Results.Json(new { availability = "unknown", stock = (Stock?)null }, statusCode: 503);
            }
        });

        app.MapPost("/supplier-reservations", async (Reservation request, IHttpClientFactory clients, CancellationToken ct) =>
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromSeconds(1.5));
            try
            {
                using var response = await clients.CreateClient("reservations").PostAsJsonAsync("/reservations", request, budget.Token);
                if (response.IsSuccessStatusCode)
                {
                    var receipt = await response.Content.ReadFromJsonAsync<Receipt>(cancellationToken: budget.Token);
                    return Results.Json(receipt, statusCode: 201);
                }
            }
            catch (Exception ex) when (IsSupplierFailure(ex, ct))
            {
                // The response can fail after the supplier has committed the reservation.
            }

            return Results.Json(new { reservation = "unknown" }, statusCode: 503);
        });
    }

    private static bool IsSupplierFailure(Exception exception, CancellationToken caller) =>
        !caller.IsCancellationRequested && exception is HttpRequestException or OperationCanceledException or Polly.CircuitBreaker.BrokenCircuitException;

    private sealed record Stock(int ProductId, int Available, decimal UnitPrice);
    private sealed record Reservation(int ProductId, int Quantity);
    private sealed record Receipt(int ReservationId);
}
