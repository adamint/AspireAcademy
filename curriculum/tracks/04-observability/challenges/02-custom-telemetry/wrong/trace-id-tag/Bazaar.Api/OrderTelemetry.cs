using System.Diagnostics;
using System.Diagnostics.Metrics;

public static class OrderTelemetry
{
    private const string Name = "Bazaar.Orders";
    private static readonly ActivitySource Source = new(Name);
    private static readonly Meter Meter = new(Name);
    private static readonly Counter<long> OrdersPlaced = Meter.CreateCounter<long>("orders_placed");

    public static Activity? StartPublish() => Source.StartActivity("orders.publish");

    public static void RecordAccepted() =>
        OrdersPlaced.Add(1, new KeyValuePair<string, object?>("trace.id", Activity.Current?.TraceId.ToString()));
}
