using Microsoft.Extensions.Http.Resilience;
using Polly;

static class SupplierClients
{
    public static void AddSupplierClients(this WebApplicationBuilder builder)
    {
        builder.Services.AddHttpClient("stock", client => client.BaseAddress = new Uri("http://supplier"))
            .AddResilienceHandler("stock", pipeline => pipeline.AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = 2,
                DelayGenerator = args => ValueTask.FromResult<TimeSpan?>(
                    TimeSpan.FromMilliseconds(130 * (1 << args.AttemptNumber) + Random.Shared.Next(20))),
            }));

        builder.Services.AddHttpClient("reservations", client => client.BaseAddress = new Uri("http://supplier"));
    }
}
