using AspireAcademy.Tool;
using AspireAcademy.Tool.Curriculum;
using AspireAcademy.Tool.Grading;
using AspireAcademy.Tool.Mcp;
using AspireAcademy.Tool.Progress;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

const string Usage = """
    aspire-academy: practical Aspire challenges, graded on your machine.

    Usage:
      aspire-academy list                       List tracks and challenges
      aspire-academy start <id> [--dir <path>] [--reset]
                                                Create a workspace with the starter, or switch an existing one
      aspire-academy task                       Show the current challenge
      aspire-academy check [<id>]               Grade the app in this workspace
      aspire-academy hint [<n>]                 Reveal the next hint (or hints 1..n)
      aspire-academy status                     Show your progress
      aspire-academy login                      Sign in with GitHub to sync XP to learnaspire.dev
      aspire-academy logout                     Sign out (local progress is kept)
      aspire-academy mcp                        Run the MCP server (stdio) for your AI client
      aspire-academy verify [<id>]              Maintainers: check solutions pass and wrong solutions fail

    Lessons: https://learnaspire.dev
    """;

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    Console.WriteLine(Usage);
    return 0;
}

var catalog = Catalog.Load();
var academy = new Academy(catalog, Directory.GetCurrentDirectory());
var rest = args.Skip(1).ToList();

switch (args[0])
{
    case "list":
        Console.WriteLine(academy.List());
        return 0;

    case "start":
    {
        var id = rest.FirstOrDefault(a => !a.StartsWith('-'));
        if (id is null)
        {
            return Fail("Usage: aspire-academy start <id> [--dir <path>] [--reset]");
        }
        var dirIndex = rest.IndexOf("--dir");
        var dir = dirIndex >= 0 && dirIndex + 1 < rest.Count ? rest[dirIndex + 1] : null;
        var (ok, message) = academy.Start(id, dir, rest.Contains("--reset"));
        Console.WriteLine(message);
        return ok ? 0 : 1;
    }

    case "task":
        return academy.CurrentChallenge is { } current ? Print(academy.Task(current)) : NotInWorkspace();

    case "hint":
    {
        if (academy.CurrentChallenge is not { } challenge)
        {
            return NotInWorkspace();
        }
        int? number = rest.Count > 0 && int.TryParse(rest[0], out var n) ? n : null;
        return Print(academy.Hint(challenge, number));
    }

    case "check":
    {
        var challenge = rest.Count > 0 ? catalog.FindChallenge(rest[0]) : academy.CurrentChallenge;
        if (challenge is null)
        {
            return rest.Count > 0 ? Fail($"Unknown challenge '{rest[0]}'.") : NotInWorkspace();
        }
        var root = academy.Workspace?.Root ?? Directory.GetCurrentDirectory();
        Console.WriteLine($"Checking '{challenge.Id}' in {root}");
        var report = await academy.CheckAsync(challenge, root, line => Console.WriteLine(line));
        Console.WriteLine();
        Console.WriteLine(academy.FormatReport(challenge, report));
        return report.Passed ? 0 : 1;
    }

    case "status":
        return Print(await academy.StatusAsync());

    case "login":
    {
        var baseUrl = AcademyApi.DefaultBaseUrl;
        var devIndex = rest.IndexOf("--dev");
        try
        {
            var credentials = devIndex >= 0 && devIndex + 1 < rest.Count
                ? await academy.Api.DevLoginAsync(baseUrl, rest[devIndex + 1], default)
                : await academy.Api.LoginWithDeviceFlowAsync(baseUrl, start =>
                    Console.WriteLine($"Open {start.VerificationUri} and enter the code {start.UserCode}. Waiting..."), default);
            Console.WriteLine(await academy.LoginAsync(credentials));
            return 0;
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TimeoutException or UnauthorizedAccessException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return Fail($"Sign-in failed: {e.Message}");
        }
    }

    case "logout":
        return Print(Academy.Logout());

    case "mcp":
    {
        var builder = Host.CreateApplicationBuilder();
        // stdout belongs to the MCP protocol.
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton(new Academy(catalog, Directory.GetCurrentDirectory(), rememberLastWorkspace: true));
        builder.Services
            .AddMcpServer(o => o.ServerInfo = new() { Name = "aspire-academy", Version = typeof(Academy).Assembly.GetName().Version?.ToString() ?? "0.0.0" })
            .WithStdioServerTransport()
            .WithTools<AcademyTools>();
        await builder.Build().RunAsync();
        return 0;
    }

    case "verify":
    {
        var challenges = rest.Count > 0
            ? [catalog.FindChallenge(rest[0]) ?? throw new ArgumentException($"Unknown challenge '{rest[0]}'.")]
            : catalog.Challenges.ToList();
        var bad = 0;
        foreach (var challenge in challenges)
        {
            var outcomes = await Verifier.VerifyAsync(challenge, Console.WriteLine);
            bad += outcomes.Count(o => !o.Ok);
        }
        Console.WriteLine(bad == 0 ? $"All {challenges.Count} challenges verified." : $"{bad} variant(s) didn't grade as expected.");
        return bad == 0 ? 0 : 1;
    }

    default:
        return Fail($"Unknown command '{args[0]}'.\n\n{Usage}");
}

static int Print(string text)
{
    Console.WriteLine(text);
    return 0;
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}

static int NotInWorkspace() =>
    Fail("No current challenge here. Run `aspire-academy start <id>` first, or `aspire-academy list` to pick one.");
