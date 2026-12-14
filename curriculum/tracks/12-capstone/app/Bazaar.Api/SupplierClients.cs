using Microsoft.Extensions.Http.Resilience;
using Polly;

static class SupplierClients
{
    public static void AddSupplierClients(this WebApplicationBuilder builder)
    {
        builder.Services.AddHttpClient("stock", client => client.BaseAddress = new Uri("http://supplier"));

        builder.Services.AddHttpClient("reservations", client => client.BaseAddress = new Uri("http://supplier"))
            .AddResilienceHandler("reservation", pipeline => pipeline.AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = 2,
                Delay = TimeSpan.FromMilliseconds(100),
            }));
    }
}
