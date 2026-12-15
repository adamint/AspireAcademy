using Microsoft.Extensions.Http.Resilience;
using Polly;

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
            options.Retry.BackoffType = DelayBackoffType.Exponential;
            options.Retry.Delay = TimeSpan.FromMilliseconds(220);
            options.Retry.UseJitter = false;
        });
}
