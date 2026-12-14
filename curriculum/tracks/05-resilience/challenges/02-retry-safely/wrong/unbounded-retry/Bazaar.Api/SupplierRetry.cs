using Microsoft.Extensions.Http.Resilience;

static class SupplierRetry
{
    public static void Add(IServiceCollection services) => services.AddSupplierClient("supplier-retry")
        .RemoveAllResilienceHandlers()
        .AddStandardResilienceHandler(options =>
        {
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(2);
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(700);
            options.Retry.MaxRetryAttempts = int.MaxValue;
            options.Retry.DisableForUnsafeHttpMethods();
            options.Retry.DelayGenerator = args => new ValueTask<TimeSpan?>(TimeSpan.FromMilliseconds(
                220 * Math.Pow(2, args.AttemptNumber) * (0.78 + Random.Shared.NextDouble() * 0.44)));
        });
}
