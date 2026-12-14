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
        await WorkerControl.StopAsync(fixture.App);
        try
        {
            requests.CancelAfter(TimeSpan.FromSeconds(20));
            Assert.Contains("<h1>Harbor Market</h1>", await web.GetStringAsync("/", requests.Token));

            using var accepted = await api.PostAsJsonAsync("/orders", new { productId = 1, quantity = 1 }, requests.Token);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            var order = await accepted.Content.ReadFromJsonAsync<AcceptedOrder>(requests.Token);
            Assert.NotNull(order);
            var status = await api.GetFromJsonAsync<ObservedOrder>($"/development/orders/{order.OrderId}", requests.Token);
            Assert.NotNull(status);
            Assert.Equal(order.OrderId, status.OrderId);
            Assert.Equal("pending", status.Status);
        }
        finally
        {
            await WorkerControl.StartAsync(fixture.App);
        }
    }

    private sealed record AcceptedOrder(Guid OrderId);
    private sealed record ObservedOrder(Guid OrderId, string Status);
}
