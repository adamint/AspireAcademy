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
            using var response = await client.GetAsync(check.Path ?? "/", ct);
            var expected = check.Status ?? 200;
            if ((int)response.StatusCode != expected)
            {
                return Assertions.Result(check, $"GET {check.Path} on '{check.Resource}' returned {(int)response.StatusCode}, expected {expected}.");
            }
            if (check.Contains is not null)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                if (!body.Contains(check.Contains, StringComparison.OrdinalIgnoreCase))
                {
                    return Assertions.Result(check, $"GET {check.Path} on '{check.Resource}' didn't contain '{check.Contains}'.");
                }
            }
            return Assertions.Result(check, null);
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
