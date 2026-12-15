using System.Diagnostics;
using System.Text.Json;
using AspireAcademy.Tool.Curriculum;
using AspireAcademy.Tool.Grading;
using AspireAcademy.Tool.Mcp;
using AspireAcademy.Tool.Progress;
using AspireAcademy.Tool.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using YamlDotNet.Core;

namespace AspireAcademy.Tool;

// The command line. `.academy/academy.cs` in a learner workspace calls RunAsync with its own folder.
public static class Cli
{
    static string Usage => $"""
        Aspire Academy: practical Aspire challenges, graded on your machine.

        Usage: {Commands.Name} <command>

          list                        List tracks and challenges
          start [<id>] [--reset]      Start a challenge (the next unfinished one if you leave out the id)
          next                        Start the next unfinished challenge
          task                        Show the current challenge
          check [--quick]             Build and run your code for the current challenge
          hint [<n>]                  Reveal the next hint (or hints 1..n)
          status                      Show your progress
          sync                        Update the grader and curriculum. Your code isn't touched
          login                       Sign in with GitHub to sync milestones to learnaspire.dev
          logout                      Sign out (local progress is kept)
          mcp                         Run the MCP server (stdio) for your AI client

        Add --verbose for error details.

        Lessons: https://learnaspire.dev
        """;

    public static async Task<int> RunAsync(string[] args, string? academyDirectory = null)
    {
        var verbose = args.Contains("--verbose");
        var commandArgs = args.Where(arg => arg != "--verbose").ToArray();
        var grading = commandArgs.FirstOrDefault() is "check" or "verify";
        academyDirectory = academyDirectory is null ? null : WorkspacePaths.FullPath(academyDirectory);
        Commands.Configure(academyDirectory, Directory.GetCurrentDirectory());
        using var cancellation = new CancellationTokenSource();
        if (grading) Console.CancelKeyPress += Cancel;
        try
        {
            return await RunCommandAsync(commandArgs, academyDirectory, cancellation.Token);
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
    }

    static async Task<int> RunCommandAsync(string[] args, string? academyDirectory, CancellationToken ct)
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
            "next" or "sync" or "list" or "task" or "status" or "logout" or "mcp" or "-h" or "--help" or "help" => Parse(args),
            _ => throw new ArgumentException($"Unknown command '{command}'. Run `{Commands.Name} help`."),
        };
        if (command is "-h" or "--help" or "help")
        {
            return Print(Usage);
        }

        var curriculum = Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_CURRICULUM") is { Length: > 0 } overridden
            ? overridden
            : academyDirectory is null ? Catalog.DefaultRoot : Path.Combine(academyDirectory, "curriculum");
        var academyRoot = academyDirectory is null ? null : Path.GetDirectoryName(academyDirectory);

        if (command is "sync" or "start" or "next" && academyDirectory is not null)
        {
            var note = await GraderUpdate.UpdateAsync(academyDirectory, explicitRequest: command == "sync", ct);
            if (note is not null)
            {
                Console.WriteLine(note);
            }
            if (command == "sync")
            {
                return 0;
            }
        }
        else if (command == "sync")
        {
            return Fail("Run sync from an Aspire Academy workspace (a folder with .academy/academy.cs).");
        }

        var catalog = Catalog.Load(curriculum);
        var academy = new Academy(catalog, Directory.GetCurrentDirectory(), academyRoot: academyRoot);
        switch (command)
        {
            case "list":
                return Print(academy.List());
            case "start" or "next":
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
                builder.Services.AddSingleton(new Academy(catalog, Directory.GetCurrentDirectory(), academyRoot: academyRoot, rememberLastWorkspace: true));
                builder.Services
                    .AddMcpServer(o => o.ServerInfo = new() { Name = "aspire-academy", Version = AcademyApi.ToolVersion })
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
                throw new ArgumentException($"Unexpected argument '{arg}' for {args[0]}. Run `{Commands.Name} help`.");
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
        Fail($"No current challenge here. Run `{Commands.Name} start` to begin, or `{Commands.Name} list` to pick one.");
}

// The command learners type, as it should appear in messages: `dotnet <path to academy.cs>`.
public static class Commands
{
    public const string Default = "dotnet .academy/academy.cs";

    public static string Name { get; private set; } = Default;

    public static void Configure(string? academyDirectory, string workingDirectory)
    {
        if (academyDirectory is null)
        {
            Name = Default;
            return;
        }
        var entry = Path.Combine(academyDirectory, "academy.cs");
        var root = Path.GetDirectoryName(academyDirectory)!;
        var cwd = WorkspacePaths.FullPath(workingDirectory);
        var inside = !Path.GetRelativePath(root, cwd).StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(Path.GetRelativePath(root, cwd));
        var path = inside ? Path.GetRelativePath(cwd, entry) : entry;
        path = path.Replace('\\', '/');
        Name = path.Contains(' ') ? $"dotnet \"{path}\"" : $"dotnet {path}";
    }
}
