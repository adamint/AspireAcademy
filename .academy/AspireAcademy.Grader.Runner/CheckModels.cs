using System.Text.Json;
using System.Text.Json.Serialization;

namespace AspireAcademy.Grader.Runner;

// One assertion from a challenge's checks list. Only the fields used by its Type are set.
public sealed class CheckSpec
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string? Hint { get; set; }

    public string? Resource { get; set; }
    public string? Kind { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    public string? Scheme { get; set; }
    public bool? External { get; set; }
    public int? Port { get; set; }
    public int? TargetPort { get; set; }
    public string? Variable { get; set; }
    public string? Value { get; set; }
    public string? Contains { get; set; }
    public bool? Secret { get; set; }
    public bool? Required { get; set; }
    public string? Annotation { get; set; }
    public string? Command { get; set; }
    public string? Span { get; set; }
    public int? Count { get; set; }
    public Dictionary<string, string>? Attributes { get; set; }
    public List<string>? AbsentAttributes { get; set; }
    public List<string>? InTraceWith { get; set; }
    public List<string>? Resources { get; set; }
    public Dictionary<string, string>? Yaml { get; set; }
    public string? Path { get; set; }
    public int? Status { get; set; }
    public string? Endpoint { get; set; }
    public int? MinTests { get; set; }

    // false turns a model check around: the thing it describes must not exist. The resource it's on still must.
    public bool? Present { get; set; }

    // resource: the project it runs, relative to the workspace (Bazaar.Api/Bazaar.Api.csproj).
    public string? Project { get; set; }

    // http: request method and JSON body. Runtime checks run in order against one app, so a POST can set up the next GET.
    public string? Method { get; set; }
    public string? Body { get; set; }
    // http: JSON Pointer -> expected value. Strings compare as text, anything else as raw JSON ("12.5", "true").
    public Dictionary<string, string>? Json { get; set; }
    // http: required response headers. An empty value only requires the header to exist.
    public Dictionary<string, string>? Headers { get; set; }
    public Dictionary<string, string>? RequestHeaders { get; set; }
    public string? NotContains { get; set; }
    public bool RetryUnsafe { get; set; }
    // http: keep retrying for up to this many seconds, for state that changes in the background (a worker, a cache expiry).
    public int? Within { get; set; }
    // http: the response, body included, has to arrive within this many seconds.
    public double? MaxSeconds { get; set; }

    // tests: names of folders under the challenge's mutants/. Each one breaks the app, and the learner's tests have to fail on it.
    public List<string>? Mutants { get; set; }

    [JsonIgnore]
    public bool IsRuntime => Type is CheckTypes.Healthy or CheckTypes.Http or CheckTypes.Invoke or CheckTypes.Trace or CheckTypes.Log;
}

public static class CheckModes
{
    public const string Run = "run";
    public const string Publish = "publish";
    public const string Deploy = "deploy";
}

public static class CheckTypes
{
    public const string Resource = "resource";
    public const string Reference = "reference";
    public const string WaitsFor = "waitsFor";
    public const string Endpoint = "endpoint";
    public const string Env = "env";
    public const string HealthCheck = "healthCheck";
    public const string Parameter = "parameter";
    public const string Annotation = "annotation";
    public const string Healthy = "healthy";
    public const string Http = "http";
    public const string Invoke = "invoke";
    public const string Trace = "trace";
    public const string Log = "log";
    public const string Artifact = "artifact";
    public const string Volume = "volume";
    public const string Command = "command";
    // Runs `dotnet test` in the learner's workspace. The tool evaluates it, not the runner.
    public const string Tests = "tests";

    public static readonly string[] All = [Resource, Reference, WaitsFor, Endpoint, Env, HealthCheck, Parameter, Annotation, Healthy, Http, Invoke, Trace, Log, Artifact, Volume, Command, Tests];
}

public sealed class CheckRequest
{
    public List<CheckSpec> Checks { get; set; } = [];
    public Dictionary<string, string> Parameters { get; set; } = [];
    public int RuntimeTimeoutSeconds { get; set; } = 90;
    public bool Quick { get; set; }
    public bool Verify { get; set; }
    public string? CancellationPath { get; set; }
    // "publish" loads the model the way `aspire publish` and `aspire deploy` see it.
    public string Mode { get; set; } = CheckModes.Run;
}

public sealed record CheckResult(string Id, string Name, bool Passed, string? Message, string? Hint)
{
    public bool Skipped { get; init; }
    public bool InfrastructureFailure { get; init; }
}

public sealed class RunnerReport
{
    [JsonIgnore]
    public bool PreserveScratch { get; set; }
    public List<CheckResult> Results { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public TimeSpan Model { get; set; }
    public TimeSpan Start { get; set; }
    public TimeSpan Runtime { get; set; }
}

public static class RunnerJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };
}
