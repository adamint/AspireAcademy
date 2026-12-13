using System.Net;
using Microsoft.Extensions.Http;

static class AcademyFixtures
{
    private const string PartnerHost = "quote-fixture.invalid";

    public static void AddAcademyFixtures(this WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsDevelopment() ||
            builder.Configuration["services:shipping:https:0"] is not { } address ||
            !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Host != PartnerHost)
        {
            return;
        }

        var fixture = new ShippingFixture();
        builder.Services.AddSingleton(fixture);
        builder.Services.Configure<HttpClientFactoryOptions>("shipping", options =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = fixture));
    }

    public static void MapAcademyFixtures(this WebApplication app)
    {
        if (app.Environment.IsDevelopment() && app.Services.GetService<ShippingFixture>() is { } fixture)
        {
            app.MapPost("/development/shipping/response/{scenario}", (string scenario) =>
            {
                if (scenario is not ("empty" or "slow"))
                {
                    return Results.NotFound();
                }

                fixture.Scenario = scenario;
                return Results.NoContent();
            });
        }
    }

    // The actual service-discovery handler still resolves the URI before it reaches this transport.
    private sealed class ShippingFixture : HttpMessageHandler
    {
        public volatile string Scenario = "quote";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri is not { Scheme: "https", Host: PartnerHost, AbsolutePath: "/v1/quote.json" })
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            var scenario = Scenario;
            if (scenario == "slow")
            {
                await Task.Delay(TimeSpan.FromSeconds(4), ct);
            }

            var json = scenario == "empty" ? "{}" : """{"amount":8.75,"currency":"CAD"}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            };
        }
    }
}
