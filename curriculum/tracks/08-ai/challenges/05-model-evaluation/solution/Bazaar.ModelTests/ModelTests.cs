using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

public sealed class ModelTests(ModelFixture fixture) : IClassFixture<ModelFixture>
{
    [Fact]
    public async Task ChatReceivesRetrievedContext()
    {
        await SetFaultAsync("none");
        using var response = await AskAsync("Brass desk lamp");
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, result.GetProperty("productIds")[0].GetInt32());
        var stats = await StatsAsync();
        var context = stats.GetProperty("attempts")[0].GetProperty("context");
        Assert.Equal(JsonValueKind.Object, context.ValueKind);
        Assert.Equal(4, context.GetProperty("id").GetInt32());
        Assert.Equal("Brass desk lamp", context.GetProperty("name").GetString());
    }

    [Fact]
    public async Task ProviderQuotaRecoversWithOneDelayedRetry()
    {
        await SetFaultAsync("rate-limit", failFirst: 1);
        using var response = await AskAsync("Cast iron skillet");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stats = await StatsAsync();
        Assert.Equal(2, stats.GetProperty("chatCalls").GetInt32());
        Assert.Equal(1, stats.GetProperty("embeddingCalls").GetInt32());
        Assert.True(stats.GetProperty("honoredRetryAfter").GetBoolean());
    }

    [Fact]
    public async Task BusyAssistantRejectsThirdColdRequest()
    {
        await SetFaultAsync("slow", delayMs: 1800);
        var first = AskAsync("Walnut desk organizer");
        var second = AskAsync("Ceramic pour-over set");
        using var wait = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        while ((await StatsAsync(wait.Token)).GetProperty("chatCalls").GetInt32() < 2)
            await Task.Delay(25, wait.Token);

        using var excess = await AskAsync("Wool throw blanket");
        using var firstResponse = await first;
        using var secondResponse = await second;
        firstResponse.EnsureSuccessStatusCode();
        secondResponse.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.TooManyRequests, excess.StatusCode);
        Assert.NotNull(excess.Headers.RetryAfter);
        Assert.Equal(2, (await StatsAsync()).GetProperty("peak").GetInt32());
    }

    private Task<HttpResponseMessage> AskAsync(string text) =>
        fixture.Api.PostAsJsonAsync("/assistant/products", new { text });

    private async Task SetFaultAsync(string mode, int delayMs = 0, int failFirst = 0)
    {
        using var response = await fixture.Model.PostAsJsonAsync("/faults", new { mode, delayMs, failFirst });
        response.EnsureSuccessStatusCode();
    }

    private Task<JsonElement> StatsAsync(CancellationToken ct = default) =>
        fixture.Model.GetFromJsonAsync<JsonElement>("/faults/stats", ct);
}
