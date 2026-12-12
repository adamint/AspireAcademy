using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

public class OrderTelemetryTests
{
    [Fact]
    public async Task ServiceDefaultsCollectsAcceptedOrders()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] = null;
        builder.ConfigureOpenTelemetry();
        var exporter = new OrderCounterExporter();
        builder.Services.AddOpenTelemetry().WithMetrics(metrics =>
            metrics.AddReader(new BaseExportingMetricReader(exporter)));
        await using var app = builder.Build();
        var provider = app.Services.GetRequiredService<MeterProvider>();

        OrderTelemetry.RecordAccepted();

        Assert.True(provider.ForceFlush());
        Assert.Equal(1L, exporter.Accepted);
    }

    [Fact]
    public async Task ServiceDefaultsCollectsOrderPublishSpans()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] = null;
        builder.ConfigureOpenTelemetry();
        var exporter = new PublishSpanExporter();
        builder.Services.AddOpenTelemetry().WithTracing(tracing =>
            tracing.SetSampler(new AlwaysOnSampler()).AddProcessor(new SimpleActivityExportProcessor(exporter)));
        await using var app = builder.Build();
        var provider = app.Services.GetRequiredService<TracerProvider>();

        OrderTelemetry.StartPublish()?.Dispose();

        Assert.True(provider.ForceFlush());
        Assert.True(exporter.SawPublishSpan, "Expected a span named orders.publish from Bazaar.Orders.");
    }

    private sealed class OrderCounterExporter : BaseExporter<Metric>
    {
        public long Accepted { get; private set; }

        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                if (metric.MeterName != "Bazaar.Orders" || metric.Name != "orders_placed"
                    || metric.MetricType != MetricType.LongSum)
                {
                    continue;
                }

                foreach (ref readonly var point in metric.GetMetricPoints())
                {
                    Accepted += point.GetSumLong();
                }
            }

            return ExportResult.Success;
        }
    }

    private sealed class PublishSpanExporter : BaseExporter<Activity>
    {
        public bool SawPublishSpan { get; private set; }

        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
            {
                SawPublishSpan |= activity.Source.Name == "Bazaar.Orders" && activity.OperationName == "orders.publish";
            }

            return ExportResult.Success;
        }
    }
}
