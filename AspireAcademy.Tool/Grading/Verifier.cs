using System.Text.RegularExpressions;
using AspireAcademy.Tool.Curriculum;
using AspireAcademy.Tool.Workspace;

namespace AspireAcademy.Tool.Grading;

// Maintainer check: every reference solution passes and every deliberately wrong solution fails.
public static partial class Verifier
{
    public sealed record Outcome(string Challenge, string Variant, bool ExpectedPass, GradeReport Report, IReadOnlyList<string>? MustFail = null)
    {
        // A wrong solution has to build and then fail a real challenge check, otherwise it isn't testing anything.
        // With wrongFails in challenge.yaml, it has to fail exactly those checks and pass every other one, so an app that
        // didn't start (which fails every runtime check) can't stand in for the bug the wrong solution was written for.
        public bool Ok => ExpectedPass
            ? Report.Passed
            : !Report.Passed && Report.Results.Any(r => r.Id == "builds" && r.Passed)
                && (MustFail is { Count: > 0 }
                    ? Report.Results.Where(r => !r.Passed && !r.Skipped).Select(r => r.Id).ToHashSet().SetEquals(MustFail)
                    : Report.Results.Any(r => r.Id is not ("apphost" or "builds" or "loads" or "preflight" or "cleanup") && !r.Passed && !r.Skipped));
    }

    public static async Task<List<Outcome>> VerifyAsync(Challenge challenge, Action<string>? log = null, CancellationToken ct = default)
    {
        var outcomes = new List<Outcome>();
        var root = Path.Combine(ChallengeGrader.WorkDirectory, "verify", Guid.NewGuid().ToString("N"));

        try
        {
            await Run("solution", expectedPass: true, dest => Materializer.Solution(challenge, dest));
            foreach (var wrong in challenge.WrongDirectories)
            {
                await Run($"wrong/{Path.GetFileName(wrong)}", expectedPass: false, dest => Materializer.Wrong(challenge, wrong, dest),
                    challenge.WrongFails.GetValueOrDefault(Path.GetFileName(wrong)));
            }
            return outcomes;
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }

        async Task Run(string variant, bool expectedPass, Action<string> materialize, List<string>? mustFail = null)
        {
            var dest = Path.Combine(root, variant.Replace('/', '-'));
            if (Directory.Exists(dest))
            {
                Directory.Delete(dest, recursive: true);
            }
            materialize(dest);
            if (Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_ASPIRE_VERSION") is { Length: > 0 } version)
            {
                RetargetAspire(dest, version);
            }
            GradeReport report;
            List<AppHostProject> appHosts;
            try { appHosts = AppHostLocator.Find(dest); }
            catch (InvalidProjectFileException) { appHosts = []; }
            try
            {
                report = await ChallengeGrader.GradeAsync(challenge, dest, progress: null, ct, quick: false, verify: true);
            }
            finally
            {
                foreach (var project in appHosts)
                {
                    ChallengeGrader.RemoveCheckProject(project);
                }
            }
            var outcome = new Outcome(challenge.Id, variant, expectedPass, report, mustFail);
            outcomes.Add(outcome);
            var failures = string.Join("; ", report.Results.Where(r => !r.Passed).Select(r => $"{r.Id}: {r.Message}"));
            log?.Invoke($"{(outcome.Ok ? "ok  " : "BAD ")} {challenge.Id} {variant}: {(report.Passed ? "passed" : "failed")}{(failures.Length > 0 ? $" ({failures})" : "")}");
        }
    }

    // The weekly drift check sets ASPIRE_ACADEMY_ASPIRE_VERSION to the latest stable Aspire and verifies every challenge against it.
    public static void RetargetAspire(string root, string version)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".csproj", StringComparison.Ordinal) || f.EndsWith(".props", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            var updated = AspirePackageVersion().Replace(text, m => $"{m.Groups[1].Value}{version}\"");
            if (updated != text)
            {
                File.WriteAllText(file, updated);
            }
        }
    }

    [GeneratedRegex(@"(Include=""Aspire\.[^""]+""\s+Version="")[^""]+""")]
    private static partial Regex AspirePackageVersion();
}
