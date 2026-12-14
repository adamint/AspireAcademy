using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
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
    const int MaxEntries = 8192;
    const int MaxRetainedBytes = 16 * 1024 * 1024;
    const string AuthHeader = "x-academy-otlp";
    readonly string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    readonly SemaphoreSlim requests = new(4);
    readonly object gate = new();
    readonly Queue<Span> spans = new();
    readonly Queue<LogRecord> logs = new();
    int retainedBytes;
    bool overflow;
    WebApplication? receiver;
    public Uri? Endpoint { get; private set; }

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
        receiver.MapPost("/v1/traces", (HttpRequest request) => ReceiveAsync(request, AddExport));
        receiver.MapPost("/v1/metrics", (HttpRequest request) => ReceiveAsync(request, null));
        receiver.MapPost("/v1/logs", (HttpRequest request) => ReceiveAsync(request, AddLogs));
        await receiver.StartAsync(ct);

        var address = receiver.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        Endpoint = new Uri(address);
        var url = $"http://localhost:{new Uri(address).Port}";
        foreach (var resource in model.Resources.OfType<IResourceWithEnvironment>())
        {
            resource.Annotations.Add(new EnvironmentCallbackAnnotation(context =>
            {
                var env = context.EnvironmentVariables;
                env["OTEL_SERVICE_NAME"] = resource.Name;
                env["OTEL_EXPORTER_OTLP_ENDPOINT"] = new HostUrl(url);
                env["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf";
                env["OTEL_EXPORTER_OTLP_HEADERS"] = $"{AuthHeader}={token}";
                foreach (var signal in new[] { "traces", "logs", "metrics" })
                {
                    var prefix = $"OTEL_EXPORTER_OTLP_{signal.ToUpperInvariant()}";
                    env[$"{prefix}_ENDPOINT"] = new HostUrl($"{url}/v1/{signal}");
                    env[$"{prefix}_PROTOCOL"] = "http/protobuf";
                    env[$"{prefix}_HEADERS"] = $"{AuthHeader}={token}";
                }
                env["OTEL_TRACES_SAMPLER"] = "always_on";
                env["OTEL_BSP_SCHEDULE_DELAY"] = "500";
                env["OTEL_BLRP_SCHEDULE_DELAY"] = "500";
            }));
        }
    }

    async Task<IResult> ReceiveAsync(HttpRequest request, Action<byte[]>? decode)
    {
        if (!request.Headers.TryGetValue(AuthHeader, out var supplied) || supplied.Count != 1 ||
            !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(supplied.ToString()), System.Text.Encoding.ASCII.GetBytes(token)))
        {
            return Results.Unauthorized();
        }
        if (!requests.Wait(0)) return Results.StatusCode(429);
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
            decode?.Invoke(buffer.ToArray());
            return Results.Bytes([], "application/x-protobuf");
        }
        catch (IOException)
        {
            return Results.BadRequest();
        }
        finally { requests.Release(); }
    }

    public void AddExport(byte[] payload)
    {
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
                    var spanId = fields.FirstOrDefault(f => f.Tag == 18).Value as byte[];
                    var span = new Span(Convert.ToHexString(traceId), service, name, merged, spanId is { Length: 8 } ? Convert.ToHexString(spanId) : null);
                    Retain(spans, span, 160 + 2 * (service.Length + name.Length + merged.Sum(p => p.Key.Length + p.Value.Length)) + 100 * merged.Count);
                }
            }
        }
    }

    public void AddLogs(byte[] payload)
    {
        foreach (var group in Fields(new CodedInputStream(payload), 10))
        {
            var data = group.FirstOrDefault(f => f.Tag == 10).Value as byte[];
            var service = data is null ? "(unknown)" : Attributes(new CodedInputStream(data), 10).GetValueOrDefault("service.name") ?? "(unknown)";
            foreach (var scope in group.Where(f => f.Tag == 18))
            {
                foreach (var fields in Fields(new CodedInputStream((byte[])scope.Value), 18))
                {
                    var trace = fields.FirstOrDefault(f => f.Tag == 74).Value as byte[];
                    var body = fields.FirstOrDefault(f => f.Tag == 42).Value as byte[];
                    var message = body is null ? null : Text(ReadFields(body).FirstOrDefault(f => f.Tag == 10).Value);
                    var name = Text(fields.FirstOrDefault(f => f.Tag == 98).Value) ?? "(unnamed)";
                    Retain(logs, new LogRecord(trace is { Length: 16 } ? Convert.ToHexString(trace) : null, service, name, message),
                        160 + 2 * (service.Length + name.Length + (message?.Length ?? 0)));
                }
            }
        }
    }

    void Retain<T>(Queue<T> queue, T item, int bytes)
    {
        lock (gate)
        {
            if (retainedBytes + bytes > MaxRetainedBytes || spans.Count + logs.Count >= MaxEntries)
            {
                overflow = true;
                return;
            }
            retainedBytes += bytes;
            queue.Enqueue(item);
        }
    }

    public async Task<string?> CheckAsync(CheckSpec check, CancellationToken ct)
    {
        var window = TimeSpan.FromSeconds(check.Within ?? 10);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            Span[] snapshot;
            LogRecord[] logSnapshot;
            bool truncated;
            lock (gate)
            {
                snapshot = spans.ToArray();
                logSnapshot = logs.ToArray();
                truncated = overflow;
            }
            var remaining = window - clock.Elapsed;
            var done = remaining <= TimeSpan.Zero || ct.IsCancellationRequested;
            if (check.Type == CheckTypes.Log)
            {
                var traces = CorrelatedTraces(snapshot, check.InTraceWith);
                if (logSnapshot.Any(log => (check.Resource is null || string.Equals(log.Service, check.Resource, StringComparison.OrdinalIgnoreCase)) &&
                    (check.Contains is null || log.Body?.Contains(check.Contains, StringComparison.Ordinal) == true) &&
                    (traces is null || log.TraceId is { } id && traces.Contains(id)))) return null;
                if (done)
                {
                    var observedLogs = string.Join("; ", logSnapshot.GroupBy(log => log.Service).Take(8).Select(g =>
                        $"{Limit(g.Key)}: {string.Join(", ", g.Select(log => Limit(log.Name)).Distinct().Take(5))}"));
                    return $"No matching log. Observed log names: {(observedLogs.Length == 0 ? "none" : observedLogs)}.";
                }
                await DelayAsync(remaining, ct);
                continue;
            }
            var expected = check.Attributes ?? [];
            var named = snapshot.Where(s => (check.Resource is null || string.Equals(s.Service, check.Resource, StringComparison.OrdinalIgnoreCase)) &&
                (check.Span is null || s.Name.Contains(check.Span, StringComparison.Ordinal))).ToList();
            var traced = CorrelatedTraces(snapshot, check.Resources);
            var candidates = named.Where(s => traced is null || traced.Contains(s.TraceId)).ToList();
            bool MatchesAttribute(Span span, KeyValuePair<string, string> pair) =>
                span.Attributes.TryGetValue(pair.Key, out var value) && (pair.Value.Length == 0 || pair.Value == value);
            var matches = candidates.Where(s => expected.All(p => MatchesAttribute(s, p)))
                .DistinctBy(s => s.SpanId is null ? (object)s : (s.TraceId, s.SpanId)).ToList();
            var forbidden = (check.AbsentAttributes ?? []).Where(key => matches.Any(s => s.Attributes.ContainsKey(key))).ToArray();
            if (forbidden.Length != 0)
            {
                return $"Matching spans carried forbidden attributes: {string.Join(", ", forbidden.Take(12).Select(Limit))}.";
            }
            if (check.Count is { } count && matches.Count > count)
                return $"Expected {count} matching spans, observed at least {matches.Count}.";
            if (check.Count is null && check.AbsentAttributes is not { Count: > 0 } && matches.Count > 0)
                return null;
            if (done)
            {
                if (remaining > TimeSpan.Zero && (check.Count is not null || check.AbsentAttributes is { Count: > 0 }))
                    return "The runtime deadline ended before the trace observation window closed.";
                if ((check.Count is not null || check.AbsentAttributes is { Count: > 0 }) && truncated)
                    return "OTLP capture limit reached; couldn't verify an exact span count or attribute absence.";
                if (check.Count is { } expectedCount)
                    return matches.Count == expectedCount ? null : $"Expected {expectedCount} matching spans, observed {matches.Count}.";
                if (matches.Count > 0) return null;
                var observed = string.Join("; ", snapshot.GroupBy(s => s.Service).Take(8).Select(g =>
                    $"{Limit(g.Key)}: {string.Join(", ", g.Select(s => s.Name).Distinct().Take(5).Select(Limit))}"));
                var missing = expected.Where(p => candidates.Count == 0 || candidates.Any(s => !MatchesAttribute(s, p))).Select(p => Limit(p.Key)).Take(12);
                return $"No matching trace. Missing or unmatched attributes: {string.Join(", ", missing.DefaultIfEmpty("none"))}. Observed spans: {(observed.Length == 0 ? "none" : observed)}.";
            }
            await DelayAsync(remaining, ct);
        }
    }

    static HashSet<string>? CorrelatedTraces(Span[] snapshot, List<string>? resources) =>
        resources is not { Count: > 0 } ? null : snapshot.GroupBy(s => s.TraceId).Where(g =>
            resources.All(r => g.Any(s => string.Equals(s.Service, r, StringComparison.OrdinalIgnoreCase)))).Select(g => g.Key).ToHashSet();

    static async Task DelayAsync(TimeSpan remaining, CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(remaining.TotalMilliseconds, 200)), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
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

    sealed record Span(string TraceId, string Service, string Name, Dictionary<string, string> Attributes, string? SpanId);
    sealed record LogRecord(string? TraceId, string Service, string Name, string? Body);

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
