using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
var app = builder.Build();
var gate = new object();
Fault fault = new("none");
var attempts = new List<Attempt>();
var embeddingCalls = 0;
var active = 0;
var peak = 0;
var clock = System.Diagnostics.Stopwatch.StartNew();

app.MapGet("/health", () => Results.Ok());
app.MapPost("/faults", (Fault next) =>
{
    lock (gate)
    {
        fault = next;
        attempts.Clear();
        embeddingCalls = 0;
        peak = active;
    }
    return Results.Ok();
});
app.MapGet("/faults/stats", () =>
{
    lock (gate)
    {
        return Results.Ok(new
        {
            chatCalls = attempts.Count,
            embeddingCalls,
            peak,
            attempts = attempts.ToArray(),
            retryGapMs = attempts.Count < 2 ? 0 : attempts[1].AtMs - attempts[0].AtMs,
            honoredRetryAfter = attempts.Count >= 2 && attempts[1].AtMs - attempts[0].AtMs >= 1000
        });
    }
});

app.MapPost("/v1/chat/completions", async (Chat request, HttpContext http) =>
{
    if (!Authorized(http)) return Results.Unauthorized();
    var prompt = request.Messages.LastOrDefault(m => m.Role == "user")?.Content ?? "";
    var context = request.Messages.FirstOrDefault(m => m.Role == "system")?.Content ?? "";
    Fault current;
    int number;
    lock (gate)
    {
        current = fault;
        attempts.Add(new Attempt(prompt, context, clock.ElapsedMilliseconds));
        number = attempts.Count;
        peak = Math.Max(peak, ++active);
    }
    try
    {
        if (current.Mode == "rate-limit" && number <= Math.Max(1, current.FailFirst))
        {
            http.Response.Headers.RetryAfter = current.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Results.Json(new { error = new { message = "Fixture quota", type = "rate_limit" } }, statusCode: 429);
        }
        if (current.Mode == "slow")
            await Task.Delay(current.DelayMs, http.RequestAborted);
        if (current.Mode == "error")
            return Results.Json(new { error = new { message = "Fixture failure", type = "server_error" } }, statusCode: 500);

        var product = context.Split('\n').FirstOrDefault(line => line.StartsWith("PRODUCT ", StringComparison.Ordinal));
        var answer = product is null ? $"Echo: {prompt}" : $"Catalog: {product["PRODUCT ".Length..]}";
        return Results.Ok(new
        {
            id = $"chatcmpl-fixture-{number}",
            @object = "chat.completion",
            created = 1700000000,
            model = request.Model,
            choices = new[] { new { index = 0, message = new { role = "assistant", content = answer }, finish_reason = "stop" } },
            usage = new { prompt_tokens = 13, completion_tokens = 7, total_tokens = 20 }
        });
    }
    finally
    {
        lock (gate) active--;
    }
});

app.MapPost("/v1/embeddings", (Embed request, HttpContext http) =>
{
    if (!Authorized(http)) return Results.Unauthorized();
    lock (gate) embeddingCalls++;
    var inputs = request.Input.ValueKind == System.Text.Json.JsonValueKind.String
        ? [request.Input.GetString()!]
        : request.Input.EnumerateArray().Select(value => value.GetString()!).ToArray();
    return Results.Ok(new
    {
        @object = "list",
        model = request.Model,
        data = inputs.Select((text, index) => new { @object = "embedding", index, embedding = Vector(text) }),
        usage = new { prompt_tokens = inputs.Length, total_tokens = inputs.Length }
    });
});

app.Run();

bool Authorized(HttpContext http) => !string.IsNullOrEmpty(app.Configuration["FixtureKey"])
    && http.Request.Headers.Authorization == $"Bearer {app.Configuration["FixtureKey"]}";

static float[] Vector(string text)
{
    var vector = new float[64];
    foreach (Match token in Regex.Matches(text.ToLowerInvariant(), "[a-z0-9]+"))
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token.Value));
        vector[hash[0] % vector.Length] += hash[1] % 2 == 0 ? 1 : -1;
    }
    if (vector.All(v => v == 0)) vector[0] = 1;
    return vector;
}

record Fault(string Mode, int DelayMs = 0, int FailFirst = 0, int RetryAfterSeconds = 1);
record Attempt(string Prompt, string Context, long AtMs);
record Chat(string Model, Message[] Messages);
record Message(string Role, string Content);
record Embed(string Model, System.Text.Json.JsonElement Input);
