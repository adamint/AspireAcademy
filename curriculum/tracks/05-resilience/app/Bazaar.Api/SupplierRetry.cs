using Microsoft.Extensions.Http.Resilience;

static class SupplierRetry
{
    public static void Add(IServiceCollection services) => services.AddSupplierClient("supplier-retry")
        .RemoveAllResilienceHandlers();
}
