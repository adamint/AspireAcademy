using Microsoft.Extensions.AI;
using OpenTelemetry.Trace;

static class ModelEndpoints
{
    public static void AddModelClients(WebApplicationBuilder builder)
    {
        const string modelTelemetry = "Bazaar.Model";
        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(modelTelemetry));

        builder.AddOpenAIClient("chat", settings =>
        {
            settings.DisableTracing = true;
            settings.DisableMetrics = true;
        }).AddChatClient()
            .UseOpenTelemetry(sourceName: modelTelemetry, configure: client => client.EnableSensitiveData = false)
            .UseOpenTelemetry(sourceName: modelTelemetry, configure: client => client.EnableSensitiveData = false);
    }

    public static void MapModelEndpoints(this WebApplication app) =>
        app.MapPost("/assistant/echo", async (Question input, IChatClient chat, CancellationToken ct) =>
        {
            var response = await chat.GetResponseAsync(input.Text, cancellationToken: ct);
            return Results.Ok(new { answer = response.Text });
        });
}

record Question(string Text);
