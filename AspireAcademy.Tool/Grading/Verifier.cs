using System.Xml.Linq;
using AspireAcademy.Grader.Runner;
using AspireAcademy.Tool.Curriculum;
using AspireAcademy.Tool.Workspace;

namespace AspireAcademy.Tool.Grading;

// Maintainer check: every reference solution passes and every deliberately wrong solution fails.
public static class Verifier
{
    public sealed record Outcome(string Challenge, string Variant, bool ExpectedPass, GradeReport Report, IReadOnlyList<string>? MustFail = null)
    {
        // A wrong solution has to build and then fail a real challenge check, otherwise it isn't testing anything.
        // A model failure can skip runtime checks. Skips are not evidence of failure.
        public bool HasInfrastructureFailure => Report.Results.Any(r => !r.Passed && !r.Skipped &&
            (r.InfrastructureFailure || r.Id is "apphost" or "builds" or "loads" or "preflight" or "cleanup"));

        public bool IsGradingDeviation => !Ok && !HasInfrastructureFailure;

        public bool Ok => ExpectedPass
            ? Report.Passed
            : !Report.Passed && !HasInfrastructureFailure && Report.Results.Any(r => r.Id == "builds" && r.Passed)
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
                report = await ChallengeGrader.GradeAsync(challenge, dest, message =>
                {
                    if (ct.IsCancellationRequested) log?.Invoke(message);
                }, ct, quick: false, verify: true);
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
            foreach (var warning in report.Warnings) log?.Invoke(warning);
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
            var doc = XDocument.Load(file, LoadOptions.PreserveWhitespace);
            var changed = false;
            foreach (var item in doc.Descendants().Prepend(doc.Root!))
            {
                var name = item.Name.LocalName;
                if (name is "PackageReference" or "PackageVersion" &&
                    (item.Attribute("Include") ?? item.Attribute("Update"))?.Value is { } package && IsVersionedAspirePackage(package))
                {
                    if (item.Attribute("Version") is { } attribute && !attribute.Value.Contains("$("))
                    {
                        attribute.Value = version;
                        changed = true;
                    }
                    else if (item.Elements().FirstOrDefault(e => e.Name.LocalName == "Version") is { } element && !element.Value.Contains("$("))
                    {
                        element.Value = version;
                        changed = true;
                    }
                }
                if (name == "Project" && item.Attribute("Sdk") is { } sdk)
                {
                    var entries = sdk.Value.Split(';');
                    var index = Array.FindIndex(entries, e => e.TrimStart().StartsWith("Aspire.AppHost.Sdk/", StringComparison.OrdinalIgnoreCase));
                    if (index >= 0)
                    {
                        entries[index] = $"Aspire.AppHost.Sdk/{version}";
                        sdk.Value = string.Join(';', entries);
                        changed = true;
                    }
                }
                if (name == "Sdk" && string.Equals((string?)item.Attribute("Name"), "Aspire.AppHost.Sdk", StringComparison.OrdinalIgnoreCase) &&
                    item.Attribute("Version") is { } sdkVersion)
                {
                    sdkVersion.Value = version;
                    changed = true;
                }
            }
            if (changed) File.WriteAllText(file, doc.ToString(SaveOptions.DisableFormatting));
        }
    }

    public static bool IsVersionedAspirePackage(string package) => VersionedFamilies.Any(f =>
        string.Equals(package, f, StringComparison.OrdinalIgnoreCase) || package.StartsWith(f + ".", StringComparison.OrdinalIgnoreCase));

    static readonly string[] VersionedFamilies =
        ["Aspire.Hosting", "Aspire.Npgsql", "Aspire.OpenAI", "Aspire.Qdrant", "Aspire.RabbitMQ", "Aspire.StackExchange.Redis"];
}
