using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsDevelopment())
        {
            return;
        }

        builder.Services.AddSingleton<OrderMetrics>();
        builder.Services.AddSingleton<OrderSpans>();
        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics.AddReader(services =>
                new BaseExportingMetricReader(services.GetRequiredService<OrderMetrics>())))
            .WithTracing(tracing => tracing.AddProcessor(services =>
                new SimpleActivityExportProcessor(services.GetRequiredService<OrderSpans>())));
    }

    public static void MapAcademyFixtures(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            return;
        }

        app.MapGet("/development/telemetry/orders", () =>
        {
            var metrics = app.Services.GetRequiredService<OrderMetrics>();
            var spans = app.Services.GetRequiredService<OrderSpans>();
            app.Services.GetRequiredService<MeterProvider>().ForceFlush();

            var measurement = metrics.Latest;
            return new
            {
                measurement.Accepted,
                measurement.TaggedPoints,
                publishSpans = spans.Publishes.Count,
                acceptedRequestParents = spans.Publishes.Count(publish => spans.AcceptedRequests.ContainsKey(publish))
            };
        });
        app.MapGet("/development/orders/recent/{productId:int}/{quantity:int}", async (
            int productId, int quantity, [FromServices] OrderStatusStore orders, CancellationToken ct) =>
            await orders.FindLatestAsync(productId, quantity, ct) is { } order
                ? Results.Ok(order)
                : Results.NotFound());
    }

    private sealed record Measurement(long Accepted, int TaggedPoints);

    private sealed class OrderMetrics : BaseExporter<Metric>
    {
        private Measurement _latest = new(0, 0);
        public Measurement Latest => Volatile.Read(ref _latest);

        public override ExportResult Export(in Batch<Metric> batch)
        {
            long accepted = 0;
            var taggedPoints = 0;
            foreach (var metric in batch)
            {
                if (metric.MeterName != "Bazaar.Orders" || metric.Name != "orders_placed" ||
                    metric.MetricType != MetricType.LongSum)
                {
                    continue;
                }

                foreach (ref readonly var point in metric.GetMetricPoints())
                {
                    accepted += point.GetSumLong();
                    if (point.Tags.Count != 0)
                    {
                        taggedPoints++;
                    }
                }
            }

            Volatile.Write(ref _latest, new Measurement(accepted, taggedPoints));
            return ExportResult.Success;
        }
    }

    private sealed class OrderSpans : BaseExporter<Activity>
    {
        public ConcurrentBag<(ActivityTraceId Trace, ActivitySpanId Parent)> Publishes { get; } = [];
        public ConcurrentDictionary<(ActivityTraceId Trace, ActivitySpanId Span), byte> AcceptedRequests { get; } = new();

        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
            {
                if (activity.Source.Name == "Bazaar.Orders" && activity.OperationName == "orders.publish")
                {
                    Publishes.Add((activity.TraceId, activity.ParentSpanId));
                }
                if (activity.Kind == ActivityKind.Server &&
                    activity.GetTagItem("http.route") is "/orders" &&
                    activity.GetTagItem("http.response.status_code") is StatusCodes.Status202Accepted)
                {
                    AcceptedRequests.TryAdd((activity.TraceId, activity.SpanId), 0);
                }
            }
            return ExportResult.Success;
        }
    }
}
