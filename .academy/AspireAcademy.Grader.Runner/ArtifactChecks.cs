using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    public static IEnumerable<string> ReadEnvironmentSecrets() =>
        Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .Where(e => Regex.IsMatch((string)e.Key, "secret|token|password|credential|key|connection", RegexOptions.IgnoreCase))
            .Select(e => (string)e.Value!);

    public static string DescribeFailure(Exception error, IEnumerable<string> secrets)
    {
        var known = secrets.Where(s => !string.IsNullOrEmpty(s)).Distinct().OrderByDescending(s => s.Length).ToArray();
        var messages = new List<string>();
        Visit(error);
        var text = string.Join("; ", messages.Distinct().Take(8));
        return text.Length <= 800 ? text : text[..800] + "…";

        void Visit(Exception ex)
        {
            if (ex is AggregateException aggregate)
            {
                foreach (var inner in aggregate.Flatten().InnerExceptions) Visit(inner);
                return;
            }
            if (messages.Count >= 12) return;
            var message = ex.Message.ReplaceLineEndings(" ");
            foreach (var secret in known)
            {
                message = message.Replace(secret, "[redacted]", StringComparison.Ordinal)
                    .Replace(Uri.EscapeDataString(secret), "[redacted]", StringComparison.Ordinal);
            }
            message = Regex.Replace(message, @"(?i)(://)[^/\s@]+@", "$1[redacted]@");
            message = Regex.Replace(message, """(?i)(\b(?:password|passwd|secret|token|key)\s*[=:]\s*)(?:"[^"]*"|'[^']*'|[^;\s,]+)""", "$1[redacted]");
            messages.Add(message.Length switch { 0 => ex.GetType().Name, > 350 => message[..350] + "…", _ => message });
            if (ex.InnerException is { } cause) Visit(cause);
        }
    }

    public static IEnumerable<string> ReadComposeSecrets(string output, string environment)
    {
        try
        {
            return Directory.Exists(output) ? Directory.EnumerateFiles(output, $".env.{environment}", SearchOption.AllDirectories)
                .SelectMany(File.ReadLines)
                .Select(line => line.Split('=', 2))
                .Where(pair => pair.Length == 2 && Regex.IsMatch(pair[0], "password|secret|token|key|connection", RegexOptions.IgnoreCase))
                .Select(pair => pair[1].Trim().Trim('"', '\''))
                .ToArray() : [];
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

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
        return await DockerAsync(directory, ComposeArguments(composeFile, envName, project).Concat(args), ct);
    }

    public static List<string> ComposeArguments(string composeFile, string envName, string project)
    {
        var directory = Path.GetDirectoryName(composeFile)!;
        var files = new List<string> { "compose", "-p", project, "-f", composeFile };
        if (Path.Combine(directory, $".env.{envName}") is { } envFile && File.Exists(envFile))
        {
            files.AddRange(["--env-file", envFile]);
        }
        return files;
    }

    public static string DockerCommand(IEnumerable<string> args, string executable = "docker") =>
        executable + " " + string.Join(' ', args.Select(a => a.All(c => char.IsAsciiLetterOrDigit(c) || "-_:./".Contains(c))
            ? a : "'" + a.Replace("'", "'\\''") + "'"));

    public static void RecordComposeCleanupFailure(RunnerReport report, string output, string project, string envName, string? composeFile)
    {
        report.PreserveScratch = true;
        var command = composeFile is null ? DockerCommand(["compose", "-p", project, "down", "-v"]) :
            DockerCommand(ComposeArguments(composeFile, envName, project).Concat(["down", "-v", "--rmi", "local"]));
        report.Results.Add(new("cleanup", "Tear down the Compose project", false,
            $"Docker couldn't tear down grading project '{project}'. Files preserved at '{output}'. Run: {command}", null));
    }

    public static async Task<bool> IsComposeProjectEmptyAsync(string workingDirectory, string project, CancellationToken ct)
    {
        var filter = $"label=com.docker.compose.project={project}";
        foreach (var command in new[] { new[] { "ps", "-aq" }, ["network", "ls", "-q"], ["volume", "ls", "-q"] })
        {
            var (exit, output) = await DockerAsync(workingDirectory, command.Concat(["--filter", filter]), ct);
            if (exit != 0 || output.Length != 0) return false;
        }
        return true;
    }

    public static async Task<int> RemoveImagesAsync(string output, CancellationToken ct, string[] images)
    {
        var directory = Directory.Exists(output) ? output : Path.GetDirectoryName(output)!;
        if (Directory.Exists(directory))
        {
            var (exit, existing) = await DockerAsync(directory, ["image", "ls", "--format", "{{.Repository}}:{{.Tag}}"], ct);
            if (exit != 0) return exit;
            var names = existing.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
            var owned = images.Where(names.Contains).ToList();
            return owned.Count == 0 ? 0 : (await DockerAsync(directory, new[] { "image", "rm" }.Concat(owned), ct)).ExitCode;
        }
        return -1;
    }

    public static async Task RemoveVolumesAsync(string runtime, string scratch, List<string> volumes, CancellationToken ct)
    {
        while (true)
        {
            var (exit, existing) = await DockerAsync(scratch, ["volume", "ls", "--format", "{{.Name}}"], ct, runtime);
            if (exit != 0) throw new InvalidOperationException();
            var names = existing.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
            var owned = volumes.Where(names.Contains).ToList();
            if (owned.Count == 0 || (await DockerAsync(scratch, new[] { "volume", "rm" }.Concat(owned), ct, runtime)).ExitCode == 0)
                return;
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }
    }

    static async Task<(int ExitCode, string Output)> DockerAsync(string directory, IEnumerable<string> args, CancellationToken ct, string executable = "docker")
    {
        var start = new ProcessStartInfo(executable)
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
