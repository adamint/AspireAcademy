using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace AspireAcademy.Grader.Runner;

// Evaluates app model assertions. Runtime assertions (healthy, http) live in CheckRunner.
public static class Assertions
{
    public static async Task<CheckResult> EvaluateAsync(CheckSpec check, DistributedApplicationModel model, DistributedApplicationExecutionContext executionContext)
    {
        try
        {
            if (check.Present == false)
            {
                return Result(check, await CheckAbsentAsync(check, model, executionContext));
            }
            var failure = check.Type switch
            {
                CheckTypes.Resource => CheckResource(check, model),
                CheckTypes.Reference => CheckRelationship(check, model, "Reference"),
                CheckTypes.WaitsFor => CheckWaitsFor(check, model),
                CheckTypes.Endpoint => CheckEndpoint(check, model),
                CheckTypes.Env => await CheckEnvAsync(check, model, executionContext),
                CheckTypes.HealthCheck => CheckHealthCheck(check, model),
                CheckTypes.Parameter => CheckParameter(check, model),
                CheckTypes.Volume => CheckVolume(check, model),
                CheckTypes.Command => CheckCommand(check, model),
                _ => $"Unknown check type '{check.Type}'.",
            };
            return Result(check, failure);
        }
        catch (Exception ex)
        {
            return Result(check, $"Check threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    // The owner (the resource, or "from") must exist; then the positive check must fail.
    static async Task<string?> CheckAbsentAsync(CheckSpec check, DistributedApplicationModel model, DistributedApplicationExecutionContext executionContext)
    {
        if (check.Type != CheckTypes.Resource && Find(model, check.From ?? check.Resource) is null)
        {
            return $"No resource named '{check.From ?? check.Resource}'. Found: {Names(model)}.";
        }
        // "Doesn't wait" means no wait of any kind unless the check names one: WaitForCompletion and WaitForStart block startup too.
        if (check.Type == CheckTypes.WaitsFor && check.Kind is null)
        {
            var waits = Find(model, check.From)!.Annotations.OfType<WaitAnnotation>().Where(a => Matches(a.Resource, check.To)).ToList();
            return waits.Count == 0 ? null : $"'{check.From}' waits for '{check.To}' ({string.Join(", ", waits.Select(w => w.WaitType switch { WaitType.WaitUntilHealthy => "WaitFor", WaitType.WaitForCompletion => "WaitForCompletion", WaitType.WaitUntilStarted => "WaitForStart", var other => other.ToString() }))}), so it can't start without it.";
        }
        var positive = await EvaluateAsync(new CheckSpec
        {
            Id = check.Id, Name = check.Name, Type = check.Type, Resource = check.Resource, Kind = check.Kind, Project = check.Project, From = check.From, To = check.To,
            Scheme = check.Scheme, External = check.External, Port = check.Port, TargetPort = check.TargetPort, Variable = check.Variable,
            Value = check.Value, Contains = check.Contains, Secret = check.Secret, Path = check.Path, Endpoint = check.Endpoint,
        }, model, executionContext);
        return positive.Passed ? $"Found something this check rules out: {check.Name}." : null;
    }

    public static CheckResult Result(CheckSpec check, string? failure) =>
        new(check.Id, check.Name, failure is null, failure, failure is null ? null : check.Hint);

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
            return $"'{c.Variable}' on '{c.Resource}' is '{value}', expected '{c.Value}'.";
        }
        if (c.Contains is not null && !value.Contains(c.Contains, StringComparison.OrdinalIgnoreCase))
        {
            return $"'{c.Variable}' on '{c.Resource}' is '{value}', expected it to contain '{c.Contains}'.";
        }
        return null;
    }

    static string? CheckHealthCheck(CheckSpec c, DistributedApplicationModel model)
    {
        var resource = Find(model, c.Resource);
        if (resource is null)
        {
            return $"No resource named '{c.Resource}'.";
        }
        return resource.Annotations.OfType<HealthCheckAnnotation>().Any()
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
        return null;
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
