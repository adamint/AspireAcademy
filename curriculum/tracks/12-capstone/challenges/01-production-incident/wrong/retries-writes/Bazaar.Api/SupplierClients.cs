using Microsoft.Extensions.Http.Resilience;
using Polly;

static class SupplierClients
{
    public static void AddSupplierClients(this WebApplicationBuilder builder)
    {
        builder.Services.AddHttpClient("stock", client => client.BaseAddress = new Uri("http://supplier"))
            .AddResilienceHandler("stock", pipeline => pipeline
                .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.6,
                    MinimumThroughput = 3,
                    SamplingDuration = TimeSpan.FromSeconds(30),
                    BreakDuration = TimeSpan.FromSeconds(3),
                })
                .AddRetry(StockRetry()));

        builder.Services.AddHttpClient("reservations", client => client.BaseAddress = new Uri("http://supplier"))
            .AddResilienceHandler("reservation", pipeline => pipeline.AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = 2,
                Delay = TimeSpan.FromMilliseconds(100),
            }));
    }

    private static HttpRetryStrategyOptions StockRetry() => new()
    {
        MaxRetryAttempts = 2,
        DelayGenerator = args => ValueTask.FromResult<TimeSpan?>(
            TimeSpan.FromMilliseconds(130 * (1 << args.AttemptNumber) + Random.Shared.Next(20))),
    };
}
