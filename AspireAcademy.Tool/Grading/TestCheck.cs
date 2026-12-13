using System.Text.RegularExpressions;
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

    static readonly HashSet<string> NotCopied = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git", "node_modules", "TestResults" };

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

        foreach (var mutant in check.Mutants ?? [])
        {
            progress?.Invoke($"Running your tests against a broken copy of the app ({mutant})...");
            var mutantDir = Path.Combine(challenge.MutantsDirectory, mutant);
            var copy = Path.Combine(Path.GetTempPath(), "aspire-academy", "mutants", $"{challenge.Id}-{mutant}-{Guid.NewGuid():N}");
            try
            {
                CopyTree(root, copy, skip: NotCopied);
                CopyTree(mutantDir, copy, skip: new(StringComparer.OrdinalIgnoreCase) { MutantDescriptionFile });
                var run = await ChallengeGrader.RunDotnetAsync(copy, ["test", Path.Combine(copy, check.Path ?? ""), "-nologo"], Timeout, ct);
                var (mutantFailed, _) = ParseSummary(run.Output);
                if (run.ExitCode == -1)
                {
                    return Result(check, $"Your tests timed out against a broken copy of the app ({mutant}), so the grader couldn't tell whether they catch it. Run `dotnet test {check.Path}` and make sure it finishes in a few minutes.");
                }
                if (mutantFailed == 0)
                {
                    var what = File.Exists(Path.Combine(mutantDir, MutantDescriptionFile))
                        ? File.ReadAllText(Path.Combine(mutantDir, MutantDescriptionFile)).Trim()
                        : mutant;
                    return Result(check, run.ExitCode == 0
                        ? $"Your tests still pass when the app has this bug: {what}"
                        : $"Your tests didn't run against the broken copy ({mutant}):\n{ChallengeGrader.SummarizeBuildErrors(run.Output)}");
                }
            }
            finally
            {
                try { Directory.Delete(copy, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        return Result(check, null);
    }

    static void CopyTree(string from, string to, HashSet<string> skip)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from).Where(f => !skip.Contains(Path.GetFileName(f))))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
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
