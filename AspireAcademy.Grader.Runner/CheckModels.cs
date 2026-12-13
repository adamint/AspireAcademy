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
    public string? NotContains { get; set; }
    // http: keep retrying for up to this many seconds, for state that changes in the background (a worker, a cache expiry).
    public int? Within { get; set; }
    // http: the response, body included, has to arrive within this many seconds.
    public double? MaxSeconds { get; set; }

    // tests: names of folders under the challenge's mutants/. Each one breaks the app, and the learner's tests have to fail on it.
    public List<string>? Mutants { get; set; }

    [JsonIgnore]
    public bool IsRuntime => Type is CheckTypes.Healthy or CheckTypes.Http;
}

public static class CheckModes
{
    public const string Run = "run";
    public const string Publish = "publish";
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
    public const string Healthy = "healthy";
    public const string Http = "http";
    public const string Volume = "volume";
    public const string Command = "command";
    // Runs `dotnet test` in the learner's workspace. The tool evaluates it, not the runner.
    public const string Tests = "tests";

    public static readonly string[] All = [Resource, Reference, WaitsFor, Endpoint, Env, HealthCheck, Parameter, Healthy, Http, Volume, Command, Tests];
}

public sealed class CheckRequest
{
    public List<CheckSpec> Checks { get; set; } = [];
    public Dictionary<string, string> Parameters { get; set; } = [];
    public int RuntimeTimeoutSeconds { get; set; } = 90;
    // "publish" loads the model the way `aspire publish` and `aspire deploy` see it.
    public string Mode { get; set; } = CheckModes.Run;
}

public sealed record CheckResult(string Id, string Name, bool Passed, string? Message, string? Hint);

public static class RunnerJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };
}
