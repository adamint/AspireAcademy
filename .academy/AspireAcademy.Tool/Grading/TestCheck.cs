using System.Text.RegularExpressions;
using System.Xml.Linq;
using AspireAcademy.Grader.Runner;
using AspireAcademy.Tool.Curriculum;

namespace AspireAcademy.Tool.Grading;

// The "tests" check runs the learner's own test project. It's how the testing track grades tests you write.
// Mutants are copies of the workspace with a bug put in on purpose. Tests that still pass on one aren't testing that behavior.
public static partial class TestCheck
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    // A mutant folder's description file. It explains the bug to the learner and isn't copied into the workspace.
    public const string MutantDescriptionFile = "mutant.txt";

    static readonly HashSet<string> NotCopied = new(StringComparer.OrdinalIgnoreCase)
        { "bin", "obj", ".git", "node_modules", "TestResults", ".venv", "venv", "__pycache__", ".aspire", ".aspire-academy" };

    public static async Task<CheckResult> RunAsync(CheckSpec check, Challenge challenge, string root, Action<string>? progress, CancellationToken ct)
    {
        var project = Path.Combine(root, check.Path ?? "");
        if (!File.Exists(project) && !Directory.Exists(project))
        {
            return Result(check, $"No test project at {check.Path}.");
        }
        var (exitCode, output) = await ChallengeGrader.RunDotnetAsync(root, ["test", project, "-nologo"], Timeout, ct);
        var (failed, passed) = ParseSummary(output);
        var minimum = check.MinTests ?? 1;
        if (exitCode != 0 || failed > 0)
        {
            return Result(check, failed > 0
                ? $"{failed} test(s) failed:\n{FailedTests(output)}"
                : ChallengeGrader.SummarizeBuildErrors(output));
        }
        if (passed < minimum)
        {
            return Result(check, $"{passed} test(s) passed, expected at least {minimum}.");
        }

        if (check.Mutants is not { Count: > 0 })
        {
            return Result(check, null);
        }

        var scratch = Path.Combine(ChallengeGrader.WorkDirectory, "mutants", Guid.NewGuid().ToString("N"));
        try
        {
            progress?.Invoke("Checking that your tests pass in an unmodified copy...");
            var baseline = await RunCopyAsync("baseline", null);
            if (baseline.ExitCode != 0 || baseline.Tests.Count(t => t.Outcome == "Passed") < minimum ||
                baseline.Tests.Any(t => t.Outcome == "Failed"))
            {
                return Result(check, "Your tests didn't pass in an unmodified copy. Fix the test setup before grading mutants.");
            }
            var passing = baseline.Tests.Where(t => t.Outcome == "Passed").Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            for (var i = 0; i < check.Mutants.Count; i++)
            {
                var mutant = check.Mutants[i];
                progress?.Invoke($"Running your tests against a broken copy of the app ({mutant})...");
                var mutantDir = Path.Combine(challenge.MutantsDirectory, mutant);
                var run = await RunCopyAsync($"mutant-{i}", mutantDir);
                if (run.ExitCode == -1)
                {
                    return Result(check, $"Your tests timed out against a broken copy of the app ({mutant}), so the grader couldn't tell whether they catch it. Run `dotnet test {check.Path}` and make sure it finishes in a few minutes.");
                }
                var failures = run.Tests.Where(t => t.Outcome == "Failed").ToList();
                if (run.ExitCode == 0)
                {
                    var what = File.Exists(Path.Combine(mutantDir, MutantDescriptionFile))
                        ? File.ReadAllText(Path.Combine(mutantDir, MutantDescriptionFile)).Trim()
                        : mutant;
                    return Result(check, $"Your tests still pass when the app has this bug: {what}");
                }
                if (failures.Count == 0 || !passing.IsSubsetOf(run.Tests.Where(t => t.Outcome is "Passed" or "Failed").Select(t => t.Name)) ||
                    failures.Any(t => !passing.Contains(t.Name) || !IsTestBodyFailure(t)))
                {
                    return Result(check, $"Mutant result inconclusive ({mutant}): expected an assertion failure, not a build, setup, or transport failure.");
                }
            }
            return Result(check, null);
        }
        finally
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }

        async Task<(int ExitCode, List<TestOutcome> Tests)> RunCopyAsync(string name, string? overlay)
        {
            var copy = Path.Combine(scratch, name);
            CopyTree(root, copy, NotCopied);
            if (overlay is not null)
            {
                CopyTree(overlay, copy, new(NotCopied, StringComparer.OrdinalIgnoreCase) { MutantDescriptionFile });
            }
            var report = Path.Combine(copy, "TestResults");
            var run = await ChallengeGrader.RunDotnetAsync(copy,
                ["test", Path.Combine(copy, check.Path ?? ""), "-nologo", "--logger", "trx", "--results-directory", report], Timeout, ct);
            var tests = Directory.Exists(report)
                ? Directory.EnumerateFiles(report, "*.trx").SelectMany(file => ParseTrx(XDocument.Load(file))).ToList()
                : [];
            return (run.ExitCode, tests);
        }
    }

    public sealed record TestOutcome(string Name, string Outcome, string Error, string Stack, string? Method);

    public static IEnumerable<TestOutcome> ParseTrx(XDocument report)
    {
        var ns = report.Root!.Name.Namespace;
        var definitions = report.Descendants(ns + "UnitTest").ToDictionary(
            e => (string)e.Attribute("id")!, e => e.Element(ns + "TestMethod"));
        foreach (var result in report.Descendants(ns + "UnitTestResult"))
        {
            var method = definitions.GetValueOrDefault((string?)result.Attribute("testId") ?? "");
            var error = result.Descendants(ns + "ErrorInfo").FirstOrDefault();
            yield return new((string?)result.Attribute("testName") ?? "", (string?)result.Attribute("outcome") ?? "",
                (string?)error?.Element(ns + "Message") ?? "", (string?)error?.Element(ns + "StackTrace") ?? "",
                method is null ? null : $"{(string?)method.Attribute("className")}.{(string?)method.Attribute("name")}");
        }
    }

    public static bool IsTestBodyFailure(TestOutcome test) =>
        test.Method is { } method && test.Stack.Contains($"{method}(", StringComparison.Ordinal) &&
        AssertionFailure().IsMatch(test.Error) && !SetupFailure().IsMatch($"{test.Error}\n{test.Stack}");

    [GeneratedRegex(@"^\s*(?:Assert(?:ion)?[.: ]|Expected\s*:|(?:Xunit\.Sdk\.[\w.]+Exception|NUnit\.Framework\.AssertionException|Microsoft\.VisualStudio\.TestTools\.UnitTesting\.AssertFailedException)\s*:)", RegexOptions.IgnoreCase)]
    private static partial Regex AssertionFailure();

    [GeneratedRegex(@"fixture type|class fixture|collection fixture|InitializeAsync\(|DisposeAsync\(|WaitForResourceHealthyAsync\(|DistributedApplication\.StartAsync\(|Test host process crashed|OneTimeSetUp|SetUp\s*:|\b(?:HttpRequestException|IOException|SocketException|TimeoutException|TaskCanceledException|OperationCanceledException)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SetupFailure();

    static void CopyTree(string from, string to, HashSet<string> skip)
    {
        Directory.CreateDirectory(to);
        foreach (var file in new DirectoryInfo(from).EnumerateFiles().Where(f => !skip.Contains(f.Name) && f.LinkTarget is null))
        {
            file.CopyTo(Path.Combine(to, file.Name), overwrite: true);
        }
        foreach (var dir in new DirectoryInfo(from).GetDirectories().Where(d => !skip.Contains(d.Name) && d.LinkTarget is null))
        {
            CopyTree(dir.FullName, Path.Combine(to, dir.Name), skip);
        }
    }

    static CheckResult Result(CheckSpec check, string? failure) =>
        new(check.Id, check.Name, failure is null, failure, failure is null ? null : check.Hint);

    public static (int Failed, int Passed) ParseSummary(string output)
    {
        int failed = 0, passed = 0;
        foreach (Match match in SummaryLine().Matches(output))
        {
            failed += int.Parse(match.Groups[1].Value);
            passed += int.Parse(match.Groups[2].Value);
        }
        return (failed, passed);
    }

    // "  Failed Bazaar.Tests.StoreTests.ListsProducts [1 s]" then "  Error Message:" and the message on the next line.
    public static string FailedTests(string output)
    {
        var lines = output.Split('\n');
        var found = new List<string>();
        for (var i = 0; i < lines.Length && found.Count < 5; i++)
        {
            var match = FailedLine().Match(lines[i]);
            if (!match.Success)
            {
                continue;
            }
            var message = "";
            for (var j = i + 1; j < Math.Min(lines.Length, i + 6); j++)
            {
                if (lines[j].Trim() == "Error Message:" && j + 1 < lines.Length)
                {
                    message = lines[j + 1].Trim();
                    break;
                }
            }
            found.Add($"- {match.Groups[1].Value}{(message.Length > 0 ? $": {message}" : "")}");
        }
        return found.Count > 0 ? string.Join("\n", found) : "Run `dotnet test` to see which ones.";
    }

    [GeneratedRegex(@"Failed:\s+(\d+),\s+Passed:\s+(\d+)")]
    private static partial Regex SummaryLine();

    [GeneratedRegex(@"^\s*Failed (\S+) \[")]
    private static partial Regex FailedLine();
}
