using System.Diagnostics;
using System.Text.Json;
using AspireAcademy.Tool;
using AspireAcademy.Tool.Curriculum;
using AspireAcademy.Tool.Grading;
using AspireAcademy.Tool.Mcp;
using AspireAcademy.Tool.Progress;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using YamlDotNet.Core;

const string Usage = """
    aspire-academy: practical Aspire challenges, graded on your machine.

    Usage:
      aspire-academy list                       List tracks and challenges
      aspire-academy start [<id>] [--dir <path>] [--reset]
                                                Create a workspace with the starter, or switch an existing one
      aspire-academy task                       Show the current challenge
      aspire-academy check [<id>] [--quick]      Build and run your code in this workspace
      aspire-academy hint [<n>]                 Reveal the next hint (or hints 1..n)
      aspire-academy status                     Show your progress
      aspire-academy login                      Sign in with GitHub to sync XP to learnaspire.dev
      aspire-academy logout                     Sign out (local progress is kept)
      aspire-academy mcp                        Run the MCP server (stdio) for your AI client

    Add --verbose for error details.

    Lessons: https://learnaspire.dev
    """;

var verbose = args.Contains("--verbose");
var commandArgs = args.Where(arg => arg != "--verbose").ToArray();
var grading = commandArgs.FirstOrDefault() is "check" or "verify";
using var cancellation = new CancellationTokenSource();
if (grading) Console.CancelKeyPress += Cancel;
try
{
    return await RunAsync(commandArgs, cancellation.Token);
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Grading cancelled.");
    return 130;
}
catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException
    or JsonException or YamlException or HttpRequestException or TimeoutException or OperationCanceledException or InvalidOperationException)
{
    return Fail(verbose ? e.ToString() : e.Message.ReplaceLineEndings(" "));
}
finally
{
    if (grading) Console.CancelKeyPress -= Cancel;
}

void Cancel(object? sender, ConsoleCancelEventArgs e)
{
    e.Cancel = true;
    _ = cancellation.CancelAsync();
}

static async Task<int> RunAsync(string[] args, CancellationToken ct)
{
    if (args.Length == 0)
    {
        return Print(Usage);
    }

    var command = args[0];
    var (position, value, flag) = command switch
    {
        "start" => Parse(args, allowPosition: true, "--dir", "--reset"),
        "check" => Parse(args, allowPosition: true, flagName: "--quick"),
        "login" => Parse(args, valueName: "--dev"),
        "hint" or "verify" => Parse(args, allowPosition: true),
        "list" or "task" or "status" or "logout" or "mcp" or "-h" or "--help" or "help" => Parse(args),
        _ => throw new ArgumentException($"Unknown command '{command}'. Run `aspire-academy --help`."),
    };
    if (command is "-h" or "--help" or "help")
    {
        return Print(Usage);
    }

    var catalog = Catalog.Load();
    var academy = new Academy(catalog, Directory.GetCurrentDirectory());
    switch (command)
    {
        case "list":
            return Print(academy.List());
        case "start":
        {
            var (ok, message) = academy.Start(position, value, flag);
            return ok ? Print(message) : Fail(message);
        }
        case "task":
            return academy.CurrentChallenge is { } current ? Print(academy.Task(current)) : NotInWorkspace();
        case "hint":
        {
            int? number = position is null ? null : int.TryParse(position, out var n) && n > 0
                ? n : throw new ArgumentException("Pass a positive hint number.");
            return academy.CurrentChallenge is { } challenge ? Print(academy.Hint(challenge, number)) : NotInWorkspace();
        }
        case "check":
        {
            var workspace = academy.Workspace;
            var id = position ?? workspace?.ChallengeId;
            if (id is null)
            {
                return NotInWorkspace();
            }
            var challenge = catalog.FindChallenge(id) ?? throw new ArgumentException($"Unknown challenge '{id}'.");
            var report = await academy.CheckAsync(challenge, workspace?.Root ?? Directory.GetCurrentDirectory(), Console.WriteLine, ct, quick: flag);
            Console.WriteLine();
            Console.WriteLine(academy.FormatReport(challenge, report));
            if (report.Passed && await academy.SyncAsync() is { } note)
            {
                Console.WriteLine(note);
            }
            return (flag ? report.Results.Any(result => result.Passed) && report.Results.All(result => result.Passed || result.Skipped)
                : report.Passed) ? 0 : 1;
        }
        case "status":
            return Print(await academy.StatusAsync());
        case "login":
        {
            var baseUrl = AcademyApi.DefaultBaseUrl;
            var credentials = value is not null
                ? await academy.Api.DevLoginAsync(baseUrl, value, default)
                : await academy.Api.LoginWithDeviceFlowAsync(baseUrl, start =>
                    Console.WriteLine($"Open {start.VerificationUri} and enter the code {start.UserCode}. Waiting..."), default);
            return Print(await academy.LoginAsync(credentials));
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
            var challenges = position is not null
                ? [catalog.FindChallenge(position) ?? throw new ArgumentException($"Unknown challenge '{position}'.")]
                : catalog.Challenges.ToList();
            var bad = 0;
            foreach (var challenge in challenges)
            {
                var outcomes = await Verifier.VerifyAsync(challenge, Console.WriteLine, ct);
                bad += outcomes.Count(o => !o.Ok);
            }
            Console.WriteLine(bad == 0 ? $"All {challenges.Count} challenges verified." : $"{bad} variant(s) didn't grade as expected.");
            return bad == 0 ? 0 : 1;
        }
        default:
            throw new UnreachableException();
    }
}

static (string? Position, string? Value, bool Flag) Parse(string[] args, bool allowPosition = false,
    string? valueName = null, string? flagName = null)
{
    string? position = null, value = null;
    var flag = false;
    for (var i = 1; i < args.Length; i++)
    {
        var arg = args[i];
        if (arg == valueName)
        {
            if (value is not null || ++i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith('-'))
            {
                throw new ArgumentException($"Pass {arg} once, followed by its value.");
            }
            value = args[i];
        }
        else if (arg == flagName && !flag)
        {
            flag = true;
        }
        else if (allowPosition && position is null && !arg.StartsWith('-') && !string.IsNullOrWhiteSpace(arg))
        {
            position = arg;
        }
        else
        {
            throw new ArgumentException($"Unexpected argument '{arg}' for {args[0]}. Run `aspire-academy --help`.");
        }
    }
    return (position, value, flag);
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
