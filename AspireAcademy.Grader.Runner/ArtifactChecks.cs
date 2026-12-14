using System.Diagnostics;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Pipelines;
using Aspire.Hosting.Publishing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using YamlDotNet.Serialization;

namespace AspireAcademy.Grader.Runner;

public static class ArtifactChecks
{
    public static async Task RunPipelineAsync(DistributedApplication app, DistributedApplicationModel model, DistributedApplicationExecutionContext executionContext, CancellationToken ct)
    {
        var services = app.Services;
        var eventing = services.GetRequiredService<IDistributedApplicationEventing>();
        await app.StartAsync(ct);
        await eventing.PublishAsync(new BeforePublishEvent(services, model), ct);
        await services.GetRequiredService<IDistributedApplicationPipeline>()
            .ExecuteAsync(new PipelineContext(model, executionContext, services, NullLogger.Instance, ct));
        await eventing.PublishAsync(new AfterPublishEvent(services, model), ct);
    }

    public static string? CheckFile(CheckSpec check, string output)
    {
        output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
        if (string.IsNullOrWhiteSpace(check.Path) || Path.IsPathRooted(check.Path) ||
            check.Path.Split(['/', '\\']).Any(p => p is "." or ".."))
        {
            return "An artifact check needs a path inside the publish output.";
        }
        var path = Path.Combine(output, check.Path);
        for (var entry = new FileInfo(path) as FileSystemInfo; entry.FullName != output;)
        {
            if (entry.LinkTarget is not null)
            {
                return "An artifact path can't use a symbolic link.";
            }
            entry = new DirectoryInfo(Path.GetDirectoryName(entry.FullName)!);
        }
        if (!File.Exists(path))
        {
            return check.Present == false && check.Yaml is not { Count: > 0 } ? null : $"No published file at '{check.Path}'.";
        }
        if (check.Present == false && check.Yaml is not { Count: > 0 })
        {
            return $"'{check.Path}' was published but shouldn't exist.";
        }
        var content = File.ReadAllText(path);
        if (check.Contains is not null && !content.Contains(check.Contains, StringComparison.OrdinalIgnoreCase))
        {
            return $"'{check.Path}' doesn't contain the required text.";
        }
        if (check.NotContains is not null && content.Contains(check.NotContains, StringComparison.OrdinalIgnoreCase))
        {
            return $"'{check.Path}' contains text it shouldn't.";
        }
        if (check.Yaml is { Count: > 0 })
        {
            JsonElement root;
            try
            {
                var yaml = new DeserializerBuilder().WithAttemptingUnquotedStringTypeDeserialization().WithDuplicateKeyChecking().Build();
                root = JsonSerializer.SerializeToElement(JsonLike(yaml.Deserialize<object>(content)));
            }
            catch (Exception ex) when (ex is YamlDotNet.Core.YamlException or JsonException or InvalidOperationException or ArgumentException)
            {
                return $"'{check.Path}' didn't contain a YAML document the grader could read.";
            }
            foreach (var (pointer, value) in check.Yaml)
            {
                if (pointer.Length > 0 && !pointer.StartsWith('/'))
                {
                    return $"'{pointer}' is not a JSON Pointer.";
                }
                var element = CheckRunner.Pointer(root, pointer);
                if (check.Present == false)
                {
                    if (element is not null)
                    {
                        return $"'{check.Path}' has a value at {pointer}, and it shouldn't.";
                    }
                }
                else if (element is null || !CheckRunner.JsonMatches(element.Value, value))
                {
                    var symbol = element is { ValueKind: JsonValueKind.String } scalar ? scalar.GetString() : null;
                    var suffix = symbol is { Length: > 3 and <= 72 } && symbol.StartsWith("${", StringComparison.Ordinal) &&
                        symbol.EndsWith('}') && symbol.AsSpan(2, symbol.Length - 3).IndexOfAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_") < 0
                        ? $" Found the variable reference {symbol}."
                        : "";
                    return $"'{check.Path}' has no matching value at {pointer}.{suffix}";
                }
            }
        }
        return null;
    }

    static object? JsonLike(object? value, int depth = 0)
    {
        if (depth > 64)
        {
            throw new InvalidOperationException("YAML is nested too deeply.");
        }
        return value switch
        {
            IDictionary<object, object> map => map.ToDictionary(p => p.Key.ToString()!, p => JsonLike(p.Value, depth + 1)),
            IList<object> list => list.Select(item => JsonLike(item, depth + 1)).ToList(),
            _ => value,
        };
    }

    public static int? SinglePublishedPort(string json, int? targetPort = null)
    {
        var ports = new HashSet<int>();
        static IEnumerable<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().ToArray() : [e];
        var records = json.TrimStart().StartsWith('[') ? [json] : json.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in records)
        {
            using var document = JsonDocument.Parse(line);
            foreach (var item in Items(document.RootElement))
            {
                if (!item.TryGetProperty("Publishers", out var publishers) || publishers.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                foreach (var publisher in publishers.EnumerateArray())
                {
                    if (targetPort is { } target && (!publisher.TryGetProperty("TargetPort", out var internalPort) ||
                        !internalPort.TryGetInt32(out var boundPort) || boundPort != target))
                    {
                        continue;
                    }
                    if (publisher.TryGetProperty("PublishedPort", out var port) && port.TryGetInt32(out var value) && value > 0)
                    {
                        ports.Add(value);
                    }
                }
            }
        }
        return ports.Count == 1 ? ports.Single() : null;
    }

    public static async Task<(int ExitCode, string Output)> ComposeAsync(string composeFile, string envName, string project, CancellationToken ct, params string[] args)
    {
        var directory = Path.GetDirectoryName(composeFile)!;
        var files = new List<string> { "compose", "-p", project, "-f", composeFile };
        if (Path.Combine(directory, $".env.{envName}") is { } envFile && File.Exists(envFile))
        {
            files.AddRange(["--env-file", envFile]);
        }
        return await DockerAsync(directory, files.Concat(args), ct);
    }

    public static async Task RemoveImagesAsync(string output, CancellationToken ct, string[] images)
    {
        var directory = Directory.Exists(output) ? output : Path.GetDirectoryName(output)!;
        if (Directory.Exists(directory))
        {
            await DockerAsync(directory, new[] { "image", "rm" }.Concat(images), ct);
        }
    }

    static async Task<(int ExitCode, string Output)> DockerAsync(string directory, IEnumerable<string> args, CancellationToken ct)
    {
        var start = new ProcessStartInfo("docker")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in args)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct);
            await Task.WhenAll(stdout, stderr).WaitAsync(ct);
            return (process.ExitCode, stdout.Result.Trim());
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
            }
            throw;
        }
    }
}
