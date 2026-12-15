using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
var clock = Stopwatch.StartNew();
var gate = new object();
Faults faults = new("none");
var requests = new List<Attempt>();
var reservations = 0;
var callsInMode = 0;

app.MapGet("/health", () => Results.Ok());
app.MapPost("/faults", (Faults next) =>
{
    if (next.Mode is not ("none" or "slow" or "error" or "down" or "flaky") ||
        next.DelayMs is < 0 or > 10000 || next.FailFirst is < 0 or > 100 ||
        next.ErrorRate is < 0 or > 1)
    {
        return Results.BadRequest();
    }

    lock (gate)
    {
        faults = next;
        callsInMode = 0;
        if (next.ResetStats)
        {
            requests.Clear();
            reservations = 0;
        }
    }
    return Results.NoContent();
});
app.MapGet("/faults/stats", () =>
{
    lock (gate)
    {
        var timestamps = requests.Select(a => a.AtMs).ToArray();
        var gets = requests.Where(a => a.Method == "GET").Select(a => a.AtMs).ToArray();
        return Results.Ok(new
        {
            requestCount = requests.Count,
            getCount = gets.Length,
            postCount = requests.Count(a => a.Method == "POST"),
            acceptedReservations = reservations,
            timestampsMs = timestamps,
            requests = requests.ToArray(),
            growingRetrySpacing = gets.Length >= 3 &&
                gets[1] - gets[0] >= 100 &&
                gets[2] - gets[1] >= 1.15 * (gets[1] - gets[0])
        });
    }
});
app.MapGet("/stock", (Delegate)ServeAsync);
app.MapPost("/reservations", (Delegate)ServeAsync);
app.Run();

async Task<IResult> ServeAsync(HttpContext context)
{
    var method = context.Request.Method;
    Faults settings;
    int number, reservation;
    lock (gate)
    {
        settings = faults;
        number = ++callsInMode;
        requests.Add(new(method, context.Request.Path.Value!, clock.ElapsedMilliseconds));
        // A write can commit before the caller sees an error. Down means the service couldn't accept it at all.
        reservation = method == "POST" && settings.Mode != "down" ? ++reservations : 0;
    }
    if (settings.Mode == "slow")
    {
        await Task.Delay(settings.DelayMs, context.RequestAborted);
    }
    if (settings.Mode == "down")
    {
        return Results.StatusCode(503);
    }
    // ErrorRate, when supplied, raises the requested fraction on a deterministic schedule, not at random.
    if ((settings.Mode == "error" && (settings.ErrorRate is null ||
            decimal.Floor(number * settings.ErrorRate.Value) > decimal.Floor((number - 1) * settings.ErrorRate.Value))) ||
        (settings.Mode == "flaky" && number <= settings.FailFirst))
    {
        return Results.StatusCode(500);
    }
    return method == "POST"
        ? Results.Json(new { reservationId = reservation }, statusCode: 201)
        : Results.Ok(new { productId = 2, available = 12, unitPrice = 19.95m });
}

sealed record Faults(string Mode, int DelayMs = 3000, int FailFirst = 2, decimal? ErrorRate = null, bool ResetStats = true);
sealed record Attempt(string Method, string Path, long AtMs);
