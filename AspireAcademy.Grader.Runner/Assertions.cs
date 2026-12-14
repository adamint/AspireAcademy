using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using System.Reflection;

namespace AspireAcademy.Grader.Runner;

// Evaluates app model assertions. Runtime assertions (healthy, http) live in CheckRunner.
public static class Assertions
{
    enum ProbeState { Present, Absent, Error }

    public static async Task<CheckResult> EvaluateAsync(CheckSpec check, DistributedApplicationModel model, DistributedApplicationExecutionContext executionContext, IServiceProvider? services = null)
    {
        if (!CheckTypes.All.Contains(check.Type) || check.IsRuntime || check.Type is CheckTypes.Tests or CheckTypes.Artifact)
        {
            return Result(check, $"Unknown model check type '{check.Type}'.");
        }
        var relationship = check.Type is CheckTypes.WaitsFor or CheckTypes.Reference;
        if (relationship ? string.IsNullOrWhiteSpace(check.From) || string.IsNullOrWhiteSpace(check.To) : string.IsNullOrWhiteSpace(check.Resource))
        {
            return Result(check, relationship ? "This check needs `from` and `to` resources." : "This check needs a resource name.");
        }
        if (check.Type == CheckTypes.Env &&
            (string.IsNullOrWhiteSpace(check.Variable) || Find(model, check.Resource) is { } resource && resource is not IResourceWithEnvironment))
        {
            return Result(check, $"An env check needs a variable and a resource that supports environment variables ('{check.Resource}').");
        }
        if (check.Type == CheckTypes.Command && string.IsNullOrWhiteSpace(check.Value))
        {
            return Result(check, "A model command check needs the command name in `value`.");
        }
        if (check.Present == false && check.Type != CheckTypes.Resource && Find(model, relationship ? check.From : check.Resource) is null)
        {
            return Result(check, $"No resource named '{(relationship ? check.From : check.Resource)}'. Found: {Names(model)}.");
        }
        if (check.Present == false && check.Type == CheckTypes.WaitsFor && check.Kind is null)
        {
            var waits = Find(model, check.From)!.Annotations.OfType<WaitAnnotation>().Where(a => Matches(a.Resource, check.To)).ToList();
            return Result(check, waits.Count == 0 ? null : $"'{check.From}' waits for '{check.To}' ({string.Join(", ", waits.Select(w => w.WaitType switch { WaitType.WaitUntilHealthy => "WaitFor", WaitType.WaitForCompletion => "WaitForCompletion", WaitType.WaitUntilStarted => "WaitForStart", var other => other.ToString() }))}), so it can't start without it.");
        }
        var (state, message) = await ProbeAsync(check, model, executionContext, services);
        return Result(check, (state, check.Present == false) switch
        {
            (ProbeState.Error, _) or (ProbeState.Absent, false) => message,
            (ProbeState.Present, true) => $"Found something this check rules out: {check.Name}.",
            _ => null,
        });
    }

    static async Task<(ProbeState State, string? Message)> ProbeAsync(CheckSpec check, DistributedApplicationModel model, DistributedApplicationExecutionContext executionContext, IServiceProvider? services)
    {
        try
        {
            var failure = check.Type switch
            {
                CheckTypes.Resource => CheckResource(check, model),
                CheckTypes.Reference => CheckRelationship(check, model, "Reference"),
                CheckTypes.WaitsFor => CheckWaitsFor(check, model),
                CheckTypes.Endpoint => CheckEndpoint(check, model),
                CheckTypes.Env => await CheckEnvAsync(check, model, executionContext),
                CheckTypes.HealthCheck => CheckHealthCheck(check, model, services),
                CheckTypes.Parameter => CheckParameter(check, model),
                CheckTypes.Annotation => CheckAnnotation(check, model),
                CheckTypes.Volume => CheckVolume(check, model),
                CheckTypes.Command => CheckCommand(check, model),
                _ => throw new InvalidOperationException(),
            };
            return (failure is null ? ProbeState.Present : ProbeState.Absent, failure);
        }
        catch (Exception ex)
        {
            return (ProbeState.Error, $"Check couldn't be evaluated ({ex.GetType().Name}).");
        }
    }

    public static CheckResult Result(CheckSpec check, string? failure) =>
        new(check.Id, check.Name, failure is null, failure, failure is null ? null : check.Hint);

    public static CheckResult Skip(CheckSpec check, string reason) =>
        new(check.Id, check.Name, false, reason, null) { Skipped = true };

    static string? CheckResource(CheckSpec c, DistributedApplicationModel model)
    {
        var resource = Find(model, c.Resource);
        if (resource is null)
        {
            return $"No resource named '{c.Resource}'. Found: {Names(model)}.";
        }
        if (c.Kind is not null && !IsKind(resource, c.Kind))
        {
            return $"'{c.Resource}' is a {resource.GetType().Name}, expected a {c.Kind} resource.";
        }
        if (c.Project is not null)
        {
            var path = resource.Annotations.OfType<IProjectMetadata>().FirstOrDefault()?.ProjectPath;
            var expected = c.Project.Replace('\\', '/');
            if (path is null || !path.Replace('\\', '/').EndsWith("/" + expected, StringComparison.OrdinalIgnoreCase))
            {
                return path is null
                    ? $"'{c.Resource}' isn't a project resource, expected it to run {c.Project}."
                    : $"'{c.Resource}' runs {Path.GetFileName(path)}, expected {c.Project}.";
            }
        }
        return null;
    }

    static string? CheckVolume(CheckSpec c, DistributedApplicationModel model)
    {
        if (Find(model, c.Resource) is not { } resource)
        {
            return $"No resource named '{c.Resource}'. Found: {Names(model)}.";
        }
        var volumes = resource.Annotations.OfType<ContainerMountAnnotation>().Where(m => m.Type == ContainerMountType.Volume).ToList();
        if (volumes.Count == 0)
        {
            return $"'{c.Resource}' has no data volume, so its data is gone when the container is recreated.";
        }
        if (c.Path is not null && !volumes.Any(v => v.Target == c.Path))
        {
            return $"'{c.Resource}' has volumes at {string.Join(", ", volumes.Select(v => v.Target))}, expected one at {c.Path}.";
        }
        var target = volumes.Where(v => c.Path is null || v.Target == c.Path).ToList();
        if (!target.Any(v => !string.IsNullOrEmpty(v.Source)))
        {
            return $"The volume at {target[0].Target} on '{c.Resource}' has no name, so a recreated container gets a new, empty one. Give it a name.";
        }
        if (!target.Any(v => !string.IsNullOrEmpty(v.Source) && !v.IsReadOnly))
        {
            return $"The volume at {target[0].Target} on '{c.Resource}' is read-only, so the database can't write to it.";
        }
        return null;
    }

    static string? CheckCommand(CheckSpec c, DistributedApplicationModel model)
    {
        if (Find(model, c.Resource) is not { } resource)
        {
            return $"No resource named '{c.Resource}'. Found: {Names(model)}.";
        }
        var commands = resource.Annotations.OfType<ResourceCommandAnnotation>().Select(a => a.Name).ToList();
        return commands.Contains(c.Value!, StringComparer.OrdinalIgnoreCase)
            ? null
            : $"'{c.Resource}' has no '{c.Value}' command. Its commands: {(commands.Count == 0 ? "none" : string.Join(", ", commands))}.";
    }

    static string? CheckRelationship(CheckSpec c, DistributedApplicationModel model, string type)
    {
        var from = Find(model, c.From);
        if (from is null)
        {
            return $"No resource named '{c.From}'.";
        }
        var hasIt = from.Annotations.OfType<ResourceRelationshipAnnotation>()
            .Any(a => a.Type == type && Matches(a.Resource, c.To));
        return hasIt ? null : $"'{c.From}' doesn't reference '{c.To}'.";
    }

    static string? CheckWaitsFor(CheckSpec c, DistributedApplicationModel model)
    {
        var from = Find(model, c.From);
        if (from is null)
        {
            return $"No resource named '{c.From}'.";
        }
        var waits = from.Annotations.OfType<WaitAnnotation>().Where(a => Matches(a.Resource, c.To)).ToList();
        if (waits.Count == 0)
        {
            return $"'{c.From}' doesn't wait for '{c.To}'.";
        }
        if (c.Kind == "completion")
        {
            return waits.Any(a => a.WaitType == WaitType.WaitForCompletion)
                ? null
                : $"'{c.From}' waits for '{c.To}' to be ready, not to finish. Use WaitForCompletion.";
        }
        // WaitForCompletion on a long-running service (a broker, a database) means never starting.
        return waits.Any(a => a.WaitType == WaitType.WaitUntilHealthy)
            ? null
            : $"'{c.From}' waits for '{c.To}' to finish, not to be ready. Use WaitFor, not WaitForCompletion.";
    }

    static string? CheckEndpoint(CheckSpec c, DistributedApplicationModel model)
    {
        var resource = Find(model, c.Resource);
        if (resource is null)
        {
            return $"No resource named '{c.Resource}'.";
        }
        var endpoints = resource.Annotations.OfType<EndpointAnnotation>().ToList();
        if (endpoints.Count == 0)
        {
            return $"'{c.Resource}' has no endpoints.";
        }
        var match = endpoints.FirstOrDefault(e =>
            (c.Endpoint is null || string.Equals(e.Name, c.Endpoint, StringComparison.OrdinalIgnoreCase)) &&
            (c.Scheme is null || string.Equals(e.UriScheme, c.Scheme, StringComparison.OrdinalIgnoreCase)) &&
            (c.External is null || e.IsExternal == c.External) &&
            // port: 0 means "no fixed port": Aspire picks one, so parallel runs and tests don't collide.
            (c.Port is null || (c.Port == 0 ? e.Port is null : e.Port == c.Port)) &&
            (c.TargetPort is null || e.TargetPort == c.TargetPort));
        if (match is not null)
        {
            return null;
        }
        var found = string.Join(", ", endpoints.Select(e =>
            $"{e.Name} ({e.UriScheme}{(e.IsExternal ? ", external" : "")}{(e.Port is { } p ? $", port {p}" : "")})"));
        return $"'{c.Resource}' has no matching endpoint. Found: {found}.";
    }

    static async Task<string?> CheckEnvAsync(CheckSpec c, DistributedApplicationModel model, DistributedApplicationExecutionContext executionContext)
    {
        var resource = Find(model, c.Resource);
        if (resource is null)
        {
            return $"No resource named '{c.Resource}'.";
        }
        if (resource is not IResourceWithEnvironment withEnv)
        {
            return $"'{c.Resource}' can't have environment variables.";
        }
        var value = await ResolveEnvironmentVariableAsync(withEnv, c.Variable!, executionContext);
        if (value is null)
        {
            return $"'{c.Resource}' has no environment variable '{c.Variable}'.";
        }
        if (c.Value is not null && value != c.Value)
        {
            return $"'{c.Variable}' on '{c.Resource}' has a different value than expected.";
        }
        if (c.Contains is not null && !value.Contains(c.Contains, StringComparison.OrdinalIgnoreCase))
        {
            return $"'{c.Variable}' on '{c.Resource}' doesn't contain the required text.";
        }
        return null;
    }

    static string? CheckHealthCheck(CheckSpec c, DistributedApplicationModel model, IServiceProvider? services)
    {
        var resource = Find(model, c.Resource);
        if (resource is null)
        {
            return $"No resource named '{c.Resource}'.";
        }
        var keys = resource.Annotations.OfType<HealthCheckAnnotation>().Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        if (c.Path is not null)
        {
            ArgumentNullException.ThrowIfNull(services);
            // Aspire 17.0.1 stores just the registration key on the resource; the probe owns the path.
            var registrations = services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
            foreach (var registration in registrations.Where(r => keys.Contains(r.Name)))
            {
                var probe = registration.Factory(services);
                var type = probe.GetType();
                object? GetField(string field) =>
                    (type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new NotSupportedException("Aspire's HTTP probe path is unavailable.")).GetValue(probe);
                var path = type.FullName switch
                {
                    "Aspire.Hosting.EndpointUriHealthCheck" or "Aspire.Hosting.ParameterUriHealthCheck" => (string?)GetField("_path"),
                    "Aspire.Hosting.StaticUriHealthCheck" => ((Uri?)GetField("_uri"))?.PathAndQuery,
                    _ => null,
                };
                if (path == c.Path)
                {
                    return null;
                }
            }
            return $"'{c.Resource}' has no HTTP health check for '{c.Path}'.";
        }
        return keys.Count > 0
            ? null
            : $"'{c.Resource}' has no health check.";
    }

    static string? CheckParameter(CheckSpec c, DistributedApplicationModel model)
    {
        var resource = Find(model, c.Resource);
        if (resource is not ParameterResource parameter)
        {
            return resource is null
                ? $"No parameter named '{c.Resource}'."
                : $"'{c.Resource}' is a {resource.GetType().Name}, not a parameter.";
        }
        if (c.Secret is { } secret && parameter.Secret != secret)
        {
            return secret ? $"'{c.Resource}' should be a secret parameter." : $"'{c.Resource}' shouldn't be secret.";
        }
        if (c.Required is { } required && parameter.Required != required)
        {
            return $"'{c.Resource}' should be {(required ? "required" : "optional")}.";
        }
        return null;
    }

    static string? CheckAnnotation(CheckSpec c, DistributedApplicationModel model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(c.Annotation);
        var resource = Find(model, c.Resource);
        if (resource is null)
        {
            return $"No resource named '{c.Resource}'.";
        }
        return resource.Annotations.Any(a => a.GetType().Name == c.Annotation || a.GetType().FullName == c.Annotation)
            ? null : $"'{c.Resource}' has no {c.Annotation}.";
    }

    // Runs the resource's environment callbacks without starting the app. Values that need
    // allocated endpoints (connection strings, service URLs) come back as manifest expressions,
    // for example "{cache.connectionString}", which keeps grading deterministic.
    static async Task<string?> ResolveEnvironmentVariableAsync(IResourceWithEnvironment resource, string name, DistributedApplicationExecutionContext executionContext)
    {
        var env = new Dictionary<string, object>();
        var context = new EnvironmentCallbackContext(executionContext, resource, env);
        foreach (var callback in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }
        if (!env.TryGetValue(name, out var value))
        {
            return null;
        }
        return value switch
        {
            string s => s,
            ParameterResource p => await p.GetValueAsync(CancellationToken.None),
            ReferenceExpression { ValueProviders.Count: 0 } e => e.Format,
            ReferenceExpression e when e.ValueProviders.All(v => v is ParameterResource) =>
                await e.GetValueAsync(CancellationToken.None),
            IManifestExpressionProvider m => m.ValueExpression,
            _ => value.ToString(),
        };
    }

    public static IResource? Find(DistributedApplicationModel model, string? name) =>
        model.Resources.FirstOrDefault(r => Matches(r, name));

    static bool Matches(IResource resource, string? name) =>
        string.Equals(resource.Name, name, StringComparison.OrdinalIgnoreCase);

    // "redis" matches RedisResource, "container" matches anything deriving from ContainerResource,
    // and "project" also matches DotnetProjectResource from AddDotnetProject.
    static bool IsKind(IResource resource, string kind)
    {
        for (var type = resource.GetType(); type is not null; type = type.BaseType)
        {
            var name = type.Name.EndsWith("Resource", StringComparison.Ordinal) ? type.Name[..^"Resource".Length] : type.Name;
            if (string.Equals(name, kind, StringComparison.OrdinalIgnoreCase) ||
                (kind.Equals("project", StringComparison.OrdinalIgnoreCase) && name == "DotnetProject"))
            {
                return true;
            }
        }
        return false;
    }

    static string Names(DistributedApplicationModel model)
    {
        var names = model.Resources.Where(r => !r.IsHiddenForGrading()).Select(r => r.Name).ToList();
        return names.Count == 0 ? "none" : string.Join(", ", names);
    }

    static bool IsHiddenForGrading(this IResource resource) =>
        resource.Name.StartsWith("__", StringComparison.Ordinal) || resource.Name.EndsWith("-rebuilder", StringComparison.Ordinal);
}
