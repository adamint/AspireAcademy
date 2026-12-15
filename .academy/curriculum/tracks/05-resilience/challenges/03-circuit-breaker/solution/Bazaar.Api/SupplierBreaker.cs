using Microsoft.Extensions.Http.Resilience;

static class SupplierBreaker
{
    public static void Add(IServiceCollection services) => services.AddSupplierClient("supplier-breaker")
        .RemoveAllResilienceHandlers()
        .AddStandardResilienceHandler(options =>
        {
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(1.2);
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(850);
            options.Retry.DisableFor(HttpMethod.Get);
            options.CircuitBreaker.MinimumThroughput = 2;
            options.CircuitBreaker.FailureRatio = 1;
            options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(5);
            options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(3);
        });
}
