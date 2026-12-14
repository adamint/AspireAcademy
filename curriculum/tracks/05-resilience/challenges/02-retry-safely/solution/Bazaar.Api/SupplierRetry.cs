using Microsoft.Extensions.Http.Resilience;

static class SupplierRetry
{
    public static void Add(IServiceCollection services) => services.AddSupplierClient("supplier-retry")
        .RemoveAllResilienceHandlers()
        .AddStandardResilienceHandler(options =>
        {
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(2);
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(700);
            options.Retry.MaxRetryAttempts = 2;
            options.Retry.DisableForUnsafeHttpMethods();
            // Bound jitter within each exponential band so the fixture can distinguish it from a fixed delay.
            var retryAfter = options.Retry.DelayGenerator;
            options.Retry.DelayGenerator = async args =>
                (retryAfter is null ? null : await retryAfter(args)) ??
                TimeSpan.FromMilliseconds(220 * Math.Pow(2, args.AttemptNumber) * (0.78 + Random.Shared.NextDouble() * 0.44));
        });
}
