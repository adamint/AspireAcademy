using System.Text.RegularExpressions;
using AspireAcademy.Grader.Runner;

namespace AspireAcademy.Tool.Grading;

// The "tests" check runs the learner's own test project. It's how the testing track grades tests you write.
public static partial class TestCheck
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    public static async Task<CheckResult> RunAsync(CheckSpec check, string root, CancellationToken ct)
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
                ? $"{failed} test(s) failed. Run `dotnet test {check.Path}` to see why."
                : ChallengeGrader.SummarizeBuildErrors(output));
        }
        return passed >= minimum
            ? Result(check, null)
            : Result(check, $"{passed} test(s) passed, expected at least {minimum}.");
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

    [GeneratedRegex(@"Failed:\s+(\d+),\s+Passed:\s+(\d+)")]
    private static partial Regex SummaryLine();
}
