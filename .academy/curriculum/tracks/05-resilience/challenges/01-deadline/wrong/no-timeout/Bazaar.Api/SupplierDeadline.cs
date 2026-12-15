using Microsoft.Extensions.Http.Resilience;

static class SupplierDeadline
{
    public static void Add(IServiceCollection services) => services.AddSupplierClient("supplier-deadline")
        .RemoveAllResilienceHandlers();
}
