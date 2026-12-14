using System.Net;
using System.Net.Http.Json;
using Aspire.Hosting.Testing;
using Xunit;

public sealed partial class BazaarTests
{
    [Fact]
    public async Task OrderSurvivesAWorkerOutage()
    {
        using var web = fixture.App.CreateHttpClient("web");
        using var api = fixture.App.CreateHttpClient("api");
        using var requests = new CancellationTokenSource();
        Guid orderId;

        await WorkerControl.StopAsync(fixture.App);
        try
        {
            requests.CancelAfter(TimeSpan.FromSeconds(20));
            Assert.Contains("<title>Harbor Market</title>", await web.GetStringAsync("/", requests.Token));

            using var accepted = await api.PostAsJsonAsync("/orders", new { productId = 1, quantity = 1 }, requests.Token);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            var order = await accepted.Content.ReadFromJsonAsync<AcceptedOrder>(requests.Token);
            Assert.NotNull(order);
            orderId = order.OrderId;
            Assert.Equal("pending", await ReadStatusAsync(api, orderId, requests.Token));
        }
        finally
        {
            await WorkerControl.StartAsync(fixture.App);
        }

        using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            while (true)
            {
                var status = await ReadStatusAsync(api, orderId, recovery.Token);
                if (status == "processed")
                {
                    return;
                }

                Assert.Equal("pending", status);
                await Task.Delay(TimeSpan.FromMilliseconds(250), recovery.Token);
            }
        }
        catch (OperationCanceledException) when (recovery.IsCancellationRequested)
        {
            Assert.Fail($"Order {orderId} didn't become processed within 20 seconds of restarting the worker.");
        }
    }

    private static async Task<string> ReadStatusAsync(HttpClient api, Guid orderId, CancellationToken ct)
    {
        var order = await api.GetFromJsonAsync<ObservedOrder>($"/development/orders/{orderId}", ct);
        Assert.NotNull(order);
        Assert.Equal(orderId, order.OrderId);
        return order.Status;
    }

    private sealed record AcceptedOrder(Guid OrderId);
    private sealed record ObservedOrder(Guid OrderId, string Status);
}
