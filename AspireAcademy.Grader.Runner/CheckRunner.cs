using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AspireAcademy.Grader.Runner;

// Loads the learner's AppHost through Aspire.Hosting.Testing and evaluates the checks.
public static class CheckRunner
{
    public static async Task<int> RunAsync(Type appHostEntryPoint, string requestPath, string resultsPath)
    {
        var request = JsonSerializer.Deserialize<CheckRequest>(await File.ReadAllTextAsync(requestPath), RunnerJson.Options)
            ?? throw new InvalidOperationException("Empty check request.");

        var builder = await DistributedApplicationTestingBuilder.CreateAsync(
            appHostEntryPoint,
            ArgsFor(request),
            (options, _) => options.DisableDashboard = true,
            CancellationToken.None);
        builder.Services.AddLogging(logging => logging.ClearProviders());

        var results = await EvaluateAsync(builder, request);
        await File.WriteAllTextAsync(resultsPath, JsonSerializer.Serialize(results, RunnerJson.Options));
        return 0;
    }

    public static string[] ArgsFor(CheckRequest request)
    {
        var args = request.Parameters.Select(p => $"Parameters:{p.Key}={p.Value}").ToList();
        if (request.Mode == CheckModes.Publish)
        {
            args.AddRange(["--operation", "publish"]);
        }
        return [.. args];
    }

    public static async Task<List<CheckResult>> EvaluateAsync(IDistributedApplicationTestingBuilder builder, CheckRequest request)
    {
        var results = new List<CheckResult>();
        await using var app = await builder.BuildAsync();
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();
        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();

        foreach (var check in request.Checks.Where(c => !c.IsRuntime))
        {
            results.Add(await Assertions.EvaluateAsync(check, model, executionContext));
        }

        var runtimeChecks = request.Checks.Where(c => c.IsRuntime).ToList();
        if (runtimeChecks.Count > 0 && request.Mode == CheckModes.Publish)
        {
            results.AddRange(runtimeChecks.Select(c => Assertions.Result(c, "Runtime checks can't run in publish mode.")));
            return results;
        }
        if (runtimeChecks.Count == 0)
        {
            return results;
        }

        IsolateFromLearnerData(model);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(request.RuntimeTimeoutSeconds));
        try
        {
            await app.StartAsync(cts.Token);
        }
        catch (Exception ex)
        {
            results.AddRange(runtimeChecks.Select(c => Assertions.Result(c, $"The app didn't start: {ex.Message}")));
            return results;
        }

        foreach (var check in runtimeChecks)
        {
            results.Add(await EvaluateRuntimeAsync(check, app, model, cts.Token));
        }
        return results;
    }

    // The model checks above already saw the learner's persistent lifetimes and data volumes. For the run, every
    // container is session-scoped and gets fresh storage, so a check never reads data you changed in pgweb, and
    // nothing is left running after it.
    public static void IsolateFromLearnerData(DistributedApplicationModel model)
    {
        foreach (var resource in model.Resources.OfType<ContainerResource>())
        {
            foreach (var lifetime in resource.Annotations.OfType<ContainerLifetimeAnnotation>().ToList())
            {
                resource.Annotations.Remove(lifetime);
            }
            resource.Annotations.Add(new ContainerLifetimeAnnotation { Lifetime = ContainerLifetime.Session });
            foreach (var volume in resource.Annotations.OfType<ContainerMountAnnotation>()
                .Where(m => m.Type == ContainerMountType.Volume && !string.IsNullOrEmpty(m.Source)).ToList())
            {
                resource.Annotations.Remove(volume);
            }
        }
    }

    public static async Task<string?> RequestAsync(HttpClient client, CheckSpec check, CancellationToken ct)
    {
        var method = new HttpMethod((check.Method ?? "GET").ToUpperInvariant());
        var path = check.Path ?? "/";
        var label = $"{method} {path} on '{check.Resource}'";
        using var request = new HttpRequestMessage(method, path);
        if (check.Body is not null)
        {
            request.Content = new StringContent(check.Body, System.Text.Encoding.UTF8, "application/json");
        }
        using var response = await client.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        var expected = check.Status ?? 200;
        if ((int)response.StatusCode != expected)
        {
            var snippet = body.Length > 300 ? body[..300] + "..." : body;
            return $"{label} returned {(int)response.StatusCode}, expected {expected}.{(snippet.Length > 0 ? $" Body: {snippet}" : "")}";
        }
        foreach (var (name, value) in check.Headers ?? [])
        {
            var values = response.Headers.TryGetValues(name, out var h) ? h : response.Content.Headers.TryGetValues(name, out var c) ? c : null;
            if (values is null)
            {
                return $"{label} has no '{name}' response header.";
            }
            if (value.Length > 0 && !values.Any(v => v.Contains(value, StringComparison.OrdinalIgnoreCase)))
            {
                return $"{label} sent '{name}: {string.Join(", ", values)}', expected it to contain '{value}'.";
            }
        }
        if (check.Contains is not null && !body.Contains(check.Contains, StringComparison.OrdinalIgnoreCase))
        {
            return $"{label} didn't contain '{check.Contains}'.";
        }
        if (check.NotContains is not null && body.Contains(check.NotContains, StringComparison.OrdinalIgnoreCase))
        {
            return $"{label} contains '{check.NotContains}', and it shouldn't.";
        }
        if (check.Json is { Count: > 0 })
        {
            JsonElement root;
            try
            {
                root = JsonDocument.Parse(body).RootElement;
            }
            catch (JsonException)
            {
                return $"{label} didn't return JSON.";
            }
            foreach (var (pointer, want) in check.Json)
            {
                if (Pointer(root, pointer) is not { } found)
                {
                    return $"{label}: the response has nothing at {pointer}.";
                }
                var actual = found.ValueKind == JsonValueKind.String ? found.GetString() : found.GetRawText();
                if (actual != want)
                {
                    return $"{label}: {pointer} is {(found.ValueKind == JsonValueKind.String ? $"\"{actual}\"" : actual)}, expected {want}.";
                }
            }
        }
        return null;
    }

    // RFC 6901 JSON Pointer, enough for "/0/price" and "/items/2/name".
    public static JsonElement? Pointer(JsonElement root, string pointer)
    {
        var current = root;
        foreach (var raw in pointer.Split('/', StringSplitOptions.None).Skip(1))
        {
            var token = raw.Replace("~1", "/").Replace("~0", "~");
            if (current.ValueKind == JsonValueKind.Array && int.TryParse(token, out var i) && i >= 0 && i < current.GetArrayLength())
            {
                current = current[i];
            }
            else if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(token, out var next))
            {
                current = next;
            }
            else
            {
                return null;
            }
        }
        return current;
    }

    static async Task<CheckResult> EvaluateRuntimeAsync(CheckSpec check, DistributedApplication app, DistributedApplicationModel model, CancellationToken ct)
    {
        if (Assertions.Find(model, check.Resource) is null)
        {
            return Assertions.Result(check, $"No resource named '{check.Resource}'.");
        }
        try
        {
            await app.ResourceNotifications.WaitForResourceHealthyAsync(check.Resource!, ct);
            if (check.Type == CheckTypes.Healthy)
            {
                return Assertions.Result(check, null);
            }

            using var client = app.CreateHttpClient(check.Resource!, check.Endpoint);
            var deadline = DateTime.UtcNow.AddSeconds(check.Within ?? 0);
            while (true)
            {
                var failure = await RequestAsync(client, check, ct);
                if (failure is null || DateTime.UtcNow >= deadline)
                {
                    return Assertions.Result(check, failure is null || check.Within is null ? failure : $"{failure} (retried for {check.Within}s)");
                }
                await Task.Delay(500, ct);
            }
        }
        catch (OperationCanceledException)
        {
            return Assertions.Result(check, $"'{check.Resource}' didn't become healthy in time. Check its logs with `aspire run`.");
        }
        catch (Exception ex)
        {
            return Assertions.Result(check, $"{ex.GetType().Name}: {ex.Message}");
        }
    }
}
