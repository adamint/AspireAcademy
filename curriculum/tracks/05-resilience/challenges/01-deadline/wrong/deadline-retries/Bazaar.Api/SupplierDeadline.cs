using Microsoft.Extensions.Http.Resilience;

static class SupplierDeadline
{
    public static void Add(IServiceCollection services) => services.AddSupplierClient("supplier-deadline")
        .RemoveAllResilienceHandlers()
        .AddStandardResilienceHandler(options =>
        {
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(1.2);
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(350);
            options.Retry.MaxRetryAttempts = 1;
            options.Retry.Delay = TimeSpan.FromMilliseconds(150);
            options.Retry.UseJitter = false;
        });
}
