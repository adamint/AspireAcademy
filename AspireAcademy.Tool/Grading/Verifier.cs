using AspireAcademy.Tool.Curriculum;
using AspireAcademy.Tool.Workspace;

namespace AspireAcademy.Tool.Grading;

// Maintainer check: every reference solution passes and every deliberately wrong solution fails.
public static class Verifier
{
    public sealed record Outcome(string Challenge, string Variant, bool ExpectedPass, GradeReport Report)
    {
        // A wrong solution has to build and then fail a real challenge check, otherwise it isn't testing anything.
        public bool Ok => ExpectedPass
            ? Report.Passed
            : !Report.Passed && Report.Results.Any(r => r.Id == "builds" && r.Passed) && Report.Results.Any(r => r.Id is not ("apphost" or "builds" or "loads") && !r.Passed);
    }

    public static async Task<List<Outcome>> VerifyAsync(Challenge challenge, Action<string>? log = null, CancellationToken ct = default)
    {
        var outcomes = new List<Outcome>();
        var root = Path.Combine(Path.GetTempPath(), "aspire-academy", "verify", challenge.Id);

        await Run("solution", expectedPass: true, dest => Materializer.Solution(challenge, dest));
        foreach (var wrong in challenge.WrongDirectories)
        {
            await Run($"wrong/{Path.GetFileName(wrong)}", expectedPass: false, dest => Materializer.Wrong(challenge, wrong, dest));
        }
        return outcomes;

        async Task Run(string variant, bool expectedPass, Action<string> materialize)
        {
            var dest = Path.Combine(root, variant.Replace('/', '-'));
            if (Directory.Exists(dest))
            {
                Directory.Delete(dest, recursive: true);
            }
            materialize(dest);
            var report = await ChallengeGrader.GradeAsync(challenge, dest, ct: ct);
            var outcome = new Outcome(challenge.Id, variant, expectedPass, report);
            outcomes.Add(outcome);
            var failures = string.Join("; ", report.Results.Where(r => !r.Passed).Select(r => $"{r.Id}: {r.Message}"));
            log?.Invoke($"{(outcome.Ok ? "ok  " : "BAD ")} {challenge.Id} {variant}: {(report.Passed ? "passed" : "failed")}{(failures.Length > 0 ? $" ({failures})" : "")}");
        }
    }
}
