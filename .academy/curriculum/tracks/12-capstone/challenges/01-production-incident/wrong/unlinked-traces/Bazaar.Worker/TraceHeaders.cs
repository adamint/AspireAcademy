using System.Diagnostics;
using System.Text;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using RabbitMQ.Client;

static class TraceHeaders
{
    private static readonly TraceContextPropagator Propagator = new();

    public static void Inject(BasicProperties properties, Activity? activity)
    {
        if (activity is not null)
        {
            properties.Headers ??= new Dictionary<string, object?>();
            properties.Headers["request-id"] = activity.TraceId.ToString();
        }
    }

    public static ActivityContext Extract(IReadOnlyBasicProperties properties) =>
        Propagator.Extract(default, properties, static (carrier, name) =>
            carrier.Headers?.TryGetValue(name, out var value) == true && value is byte[] bytes
                ? [Encoding.UTF8.GetString(bytes)]
                : []).ActivityContext;
}
