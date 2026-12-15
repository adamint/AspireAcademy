using Microsoft.Extensions.Http.Resilience;

static class SupplierDeadline
{
    public static void Add(IServiceCollection services) => services.AddSupplierClient("supplier-deadline")
        .RemoveAllResilienceHandlers()
        .AddStandardResilienceHandler(options =>
        {
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(1.2);
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(850);
            options.Retry.DisableFor(HttpMethod.Get);
        });
}
