using Microsoft.Extensions.Http.Resilience;

static class SupplierBreaker
{
    public static void Add(IServiceCollection services) => services.AddSupplierClient("supplier-breaker")
        .RemoveAllResilienceHandlers();
}
