using System.Globalization;
using System.IO.Compression;
using System.Net;
using Aspire.Hosting.ApplicationModel;
using Google.Protobuf;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AspireAcademy.Grader.Runner;

public sealed class TraceCapture : IAsyncDisposable
{
    const int MaxPayload = 4 * 1024 * 1024;
    const int MaxSpans = 8192;
    readonly Queue<Span> spans = new();
    WebApplication? receiver;

    public async Task StartAsync(DistributedApplicationModel model, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxRequestBodySize = MaxPayload;
            k.Listen(model.Resources.Any(r => r is ContainerResource) ? IPAddress.Any : IPAddress.Loopback, 0);
        });
        receiver = builder.Build();
        receiver.MapPost("/v1/traces", ReceiveAsync);
        receiver.MapPost("/v1/metrics", () => Results.Bytes([], "application/x-protobuf"));
        receiver.MapPost("/v1/logs", () => Results.Bytes([], "application/x-protobuf"));
        await receiver.StartAsync(ct);

        var address = receiver.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var url = $"http://localhost:{new Uri(address).Port}";
        foreach (var resource in model.Resources.OfType<IResourceWithEnvironment>())
        {
            resource.Annotations.Add(new EnvironmentCallbackAnnotation(context =>
            {
                var env = context.EnvironmentVariables;
                env["OTEL_SERVICE_NAME"] = resource.Name;
                env["OTEL_EXPORTER_OTLP_ENDPOINT"] = new HostUrl(url);
                env["OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"] = new HostUrl($"{url}/v1/traces");
                env["OTEL_EXPORTER_OTLP_PROTOCOL"] = env["OTEL_EXPORTER_OTLP_TRACES_PROTOCOL"] = "http/protobuf";
                env["OTEL_TRACES_SAMPLER"] = "always_on";
                env["OTEL_BSP_SCHEDULE_DELAY"] = "500";
                env.Remove("OTEL_EXPORTER_OTLP_HEADERS");
                env.Remove("OTEL_EXPORTER_OTLP_TRACES_HEADERS");
            }));
        }
    }

    async Task<IResult> ReceiveAsync(HttpRequest request)
    {
        try
        {
            using var gzip = request.Headers.ContentEncoding == "gzip" ? new GZipStream(request.Body, CompressionMode.Decompress, leaveOpen: true) : null;
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            var body = (Stream?)gzip ?? request.Body;
            for (int n; (n = await body.ReadAsync(chunk, request.HttpContext.RequestAborted)) != 0;)
            {
                if (buffer.Length + n > MaxPayload)
                {
                    return Results.StatusCode(413);
                }
                buffer.Write(chunk, 0, n);
            }
            AddExport(buffer.ToArray());
            return Results.Bytes([], "application/x-protobuf");
        }
        catch (IOException)
        {
            return Results.BadRequest();
        }
    }

    public void AddExport(byte[] payload)
    {
        var batch = new List<Span>();
        foreach (var group in Fields(new CodedInputStream(payload), 10))
        {
            var resource = group.FirstOrDefault(f => f.Tag == 10);
            var attributes = resource.Value is byte[] data ? Attributes(new CodedInputStream(data), 10) : [];
            var service = attributes.GetValueOrDefault("service.name") ?? "(unknown)";
            foreach (var scope in group.Where(f => f.Tag == 18))
            {
                foreach (var fields in Fields(new CodedInputStream((byte[])scope.Value), 18))
                {
                    var traceId = fields.FirstOrDefault(f => f.Tag == 10).Value as byte[];
                    var name = Text(fields.FirstOrDefault(f => f.Tag == 42).Value);
                    if (traceId is not { Length: 16 } || name is null)
                    {
                        continue;
                    }
                    var merged = new Dictionary<string, string>(attributes);
                    ReadAttributes(fields.Where(f => f.Tag == 74).Select(f => (byte[])f.Value), merged);
                    batch.Add(new(Convert.ToHexString(traceId), service, name, merged));
                }
            }
        }
        lock (spans)
        {
            foreach (var span in batch)
            {
                if (spans.Count == MaxSpans)
                {
                    spans.Dequeue();
                }
                spans.Enqueue(span);
            }
        }
    }

    public async Task<string?> CheckAsync(CheckSpec check, CancellationToken ct)
    {
        var window = TimeSpan.FromSeconds(check.Within ?? 10);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            Span[] snapshot;
            lock (spans)
            {
                snapshot = spans.ToArray();
            }
            var expected = check.Attributes ?? [];
            var named = snapshot.Where(s => (check.Resource is null || string.Equals(s.Service, check.Resource, StringComparison.OrdinalIgnoreCase)) &&
                (check.Span is null || s.Name.Contains(check.Span, StringComparison.Ordinal))).ToList();
            var traced = check.Resources is { Count: > 0 } resources
                ? snapshot.GroupBy(s => s.TraceId).Where(g =>
                    resources.All(r => g.Any(s => string.Equals(s.Service, r, StringComparison.OrdinalIgnoreCase)))).Select(g => g.Key).ToHashSet()
                : null;
            var candidates = named.Where(s => traced is null || traced.Contains(s.TraceId)).ToList();
            bool MatchesAttribute(Span span, KeyValuePair<string, string> pair) =>
                span.Attributes.TryGetValue(pair.Key, out var value) && (pair.Value.Length == 0 || pair.Value == value);
            if (candidates.Any(s => expected.All(p => MatchesAttribute(s, p))))
            {
                return null;
            }
            var remaining = window - clock.Elapsed;
            if (remaining <= TimeSpan.Zero || ct.IsCancellationRequested)
            {
                var observed = string.Join("; ", snapshot.GroupBy(s => s.Service).Take(8).Select(g =>
                    $"{Limit(g.Key)}: {string.Join(", ", g.Select(s => s.Name).Distinct().Take(5).Select(Limit))}"));
                var missing = expected.Where(p => candidates.Count == 0 || candidates.Any(s => !MatchesAttribute(s, p))).Select(p => Limit(p.Key)).Take(12);
                return $"No matching trace. Missing or unmatched attributes: {string.Join(", ", missing.DefaultIfEmpty("none"))}. Observed spans: {(observed.Length == 0 ? "none" : observed)}.";
            }
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(remaining.TotalMilliseconds, 200)), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Include the observed names on an overall runtime timeout too.
            }
        }
    }

    static string Limit(string name) => string.Concat(name.Take(64).Select(c => char.IsControl(c) ? ' ' : c));

    static IEnumerable<List<(uint Tag, object Value)>> Fields(CodedInputStream input, uint tag)
    {
        for (uint t; (t = input.ReadTag()) != 0;)
        {
            if (t == tag)
            {
                yield return ReadFields(input.ReadBytes().ToByteArray());
            }
            else
            {
                input.SkipLastField();
            }
        }
    }

    static List<(uint Tag, object Value)> ReadFields(byte[] data)
    {
        using var input = new CodedInputStream(data);
        var fields = new List<(uint, object)>();
        for (uint tag; (tag = input.ReadTag()) != 0;)
        {
            switch (tag & 7)
            {
                case 0: fields.Add((tag, input.ReadInt64())); break;
                case 1: fields.Add((tag, input.ReadDouble())); break;
                case 2: fields.Add((tag, input.ReadBytes().ToByteArray())); break;
                default: input.SkipLastField(); break;
            }
        }
        return fields;
    }

    static Dictionary<string, string> Attributes(CodedInputStream input, uint tag)
    {
        var result = new Dictionary<string, string>();
        foreach (var entry in Fields(input, tag))
        {
            ReadAttribute(entry, result);
        }
        return result;
    }

    static void ReadAttributes(IEnumerable<byte[]> entries, Dictionary<string, string> attributes)
    {
        foreach (var entry in entries)
        {
            ReadAttribute(ReadFields(entry), attributes);
        }
    }

    static void ReadAttribute(List<(uint Tag, object Value)> fields, Dictionary<string, string> attributes)
    {
        if (Text(fields.FirstOrDefault(f => f.Tag == 10).Value) is not { Length: > 0 } key ||
            fields.FirstOrDefault(f => f.Tag == 18).Value is not byte[] data)
        {
            return;
        }
        var value = ReadFields(data).FirstOrDefault();
        attributes[key] = value.Tag switch
        {
            10 => Text(value.Value)!,
            16 => (long)value.Value == 0 ? "false" : "true",
            24 => ((long)value.Value).ToString(CultureInfo.InvariantCulture),
            33 => ((double)value.Value).ToString(CultureInfo.InvariantCulture),
            58 => Convert.ToBase64String((byte[])value.Value),
            _ => "",
        };
    }

    static string? Text(object? value) => value is byte[] bytes ? System.Text.Encoding.UTF8.GetString(bytes) : null;

    sealed record Span(string TraceId, string Service, string Name, Dictionary<string, string> Attributes);

    public async ValueTask DisposeAsync()
    {
        if (receiver is not null)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await receiver.StopAsync(deadline.Token);
            await receiver.DisposeAsync();
        }
    }
}
