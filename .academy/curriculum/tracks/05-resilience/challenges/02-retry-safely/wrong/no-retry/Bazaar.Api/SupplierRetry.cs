using Microsoft.Extensions.Http.Resilience;

static class SupplierRetry
{
    public static void Add(IServiceCollection services) => services.AddSupplierClient("supplier-retry")
        .RemoveAllResilienceHandlers()
        .AddStandardResilienceHandler(options => options.Retry.DisableFor(HttpMethod.Get, HttpMethod.Post));
}
