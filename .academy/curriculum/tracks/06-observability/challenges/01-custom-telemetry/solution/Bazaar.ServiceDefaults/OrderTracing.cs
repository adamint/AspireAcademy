using System.Diagnostics;
using System.Text;
using OpenTelemetry.Context.Propagation;

namespace Microsoft.Extensions.Hosting;

public static class OrderTracing
{
    private static readonly ActivitySource Source = new("Bazaar.Orders");
    private static readonly TraceContextPropagator Propagator = new();

    public static Activity? StartPublish(string queue, int quantity)
    {
        var activity = Source.StartActivity("orders.publish", ActivityKind.Producer);
        activity?.SetTag("messaging.destination.name", queue);
        activity?.SetTag("bazaar.order.quantity", quantity);
        return activity;
    }

    public static IDictionary<string, object?> CreateHeaders()
    {
        var headers = new Dictionary<string, object?>();
        if (Activity.Current is { } current)
        {
            Propagator.Inject(new PropagationContext(current.Context, default), headers,
                static (carrier, name, value) => carrier[name] = value);
        }
        return headers;
    }

    public static Activity? StartProcess(IDictionary<string, object?>? headers, string queue, int quantity)
    {
        var parent = Propagator.Extract(default, headers, static (carrier, name) =>
            carrier?.TryGetValue(name, out var value) == true && value is byte[] bytes
                ? [Encoding.UTF8.GetString(bytes)]
                : []);
        var activity = Source.StartActivity("orders.process", ActivityKind.Consumer, parent.ActivityContext);
        activity?.SetTag("messaging.destination.name", queue);
        activity?.SetTag("bazaar.order.quantity", quantity);
        return activity;
    }
}
