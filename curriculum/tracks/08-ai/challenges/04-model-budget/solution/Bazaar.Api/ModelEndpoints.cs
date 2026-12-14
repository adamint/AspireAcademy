using Microsoft.Extensions.AI;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using System.ClientModel.Primitives;

static class ModelEndpoints
{
    public static void AddModelClients(WebApplicationBuilder builder)
    {
        const string modelTelemetry = "Bazaar.Model";
        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(modelTelemetry))
            .WithMetrics(metrics => metrics.AddMeter(modelTelemetry));

        builder.AddOpenAIClient("chat", settings =>
        {
            settings.DisableTracing = true;
            settings.DisableMetrics = true;
        }, configureOptions: options => options.RetryPolicy = new ClientRetryPolicy(0))
            .AddChatClient().UseOpenTelemetry(sourceName: modelTelemetry);
    }

    public static void MapModelEndpoints(this WebApplication app) =>
        app.MapPost("/assistant/echo", async (Question input, IChatClient chat, CancellationToken ct) =>
        {
            var response = await chat.GetResponseAsync(input.Text, cancellationToken: ct);
            return Results.Ok(new { answer = response.Text });
        });
}

record Question(string Text);
