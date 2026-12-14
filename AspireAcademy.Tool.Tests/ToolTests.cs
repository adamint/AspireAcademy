extern alias tool;

using tool::AspireAcademy.Tool;
using tool::AspireAcademy.Tool.Curriculum;
using tool::AspireAcademy.Tool.Grading;
using tool::AspireAcademy.Tool.Workspace;

namespace AspireAcademy.Tool.Tests;

// Tests never touch the learner's real ~/.aspire-academy.
public static class TestHome
{
    public static readonly string Path = Directory.CreateTempSubdirectory("aa-test-home-").FullName;

    [System.Runtime.CompilerServices.ModuleInitializer]
    public static void Init() => Environment.SetEnvironmentVariable("ASPIRE_ACADEMY_HOME", Path);
}

public static class Repo
{
    public static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static string ComparablePath(string path) =>
        OperatingSystem.IsMacOS() ? path.Replace("/private/var/", "/var/") : path;

    public static string Curriculum
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                var path = Path.Combine(dir.FullName, "curriculum");
                if (File.Exists(Path.Combine(path, "tracks.yaml")))
                {
                    return path;
                }
            }
            throw new InvalidOperationException("curriculum/ not found");
        }
    }

    public static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aspire-academy-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}

public class CatalogTests
{
    [Fact]
    public void EveryChallengeIsWellFormed()
    {
        var catalog = Catalog.Load(Repo.Curriculum);
        Assert.NotEmpty(catalog.Challenges);
        Assert.Equal(catalog.Challenges.Count(), catalog.Challenges.Select(c => c.Id).Distinct().Count());

        foreach (var challenge in catalog.Challenges)
        {
            Assert.True(Directory.Exists(challenge.SolutionDirectory), $"{challenge.Id} has no solution/");
            Assert.NotEmpty(challenge.WrongDirectories);
            Assert.NotEmpty(challenge.Hints);
            Assert.NotNull(catalog.FindLesson(challenge));
            Assert.All(challenge.Checks, check =>
            {
                Assert.False(string.IsNullOrWhiteSpace(check.Id));
                Assert.False(string.IsNullOrWhiteSpace(check.Name));
                Assert.Contains(check.Type, tool::AspireAcademy.Grader.Runner.CheckTypes.All);
                Assert.All(check.Mutants ?? [], m => Assert.True(Directory.Exists(Path.Combine(challenge.MutantsDirectory, m)), $"{challenge.Id} has no mutants/{m}"));
            });
            var wrongNames = challenge.WrongDirectories.Select(Path.GetFileName).ToList();
            foreach (var (wrong, ids) in challenge.WrongFails)
            {
                Assert.True(wrongNames.Contains(wrong), $"{challenge.Id}: wrongFails names missing wrong/{wrong}");
                Assert.All(ids, id => Assert.True(challenge.Checks.Any(c => c.Id == id), $"{challenge.Id}: wrongFails names unknown check '{id}'"));
            }
        }
    }

    [Fact]
    public void ListsFailedTestsWithTheirMessages()
    {
        var output = "  Failed Bazaar.Tests.StoreTests.ListsProducts [1 s]\n  Error Message:\n   Assert.Equal() Failure: Expected 3, Actual 0\n  Stack Trace:\n";
        Assert.Equal("- Bazaar.Tests.StoreTests.ListsProducts: Assert.Equal() Failure: Expected 3, Actual 0", TestCheck.FailedTests(output));
    }

    [Fact]
    public void SplitsFrontmatter()
    {
        var (frontmatter, body) = Catalog.SplitFrontmatter("---\ntitle: Hi\n---\n\nBody");
        Assert.Equal("title: Hi", frontmatter);
        Assert.Equal("\nBody", body);
    }

    [Fact]
    public void TaskShowsPrincipleTitlesWhenTheIndexIsPresent()
    {
        var root = Repo.TempDir();
        File.WriteAllText(Path.Combine(root, "tracks.yaml"), "tracks: [{id: track, folder: track}]");
        var challengeDir = Path.Combine(root, "tracks", "track", "challenges", "task");
        Directory.CreateDirectory(challengeDir);
        File.WriteAllText(Path.Combine(challengeDir, "challenge.yaml"), "id: task\nprinciples: [partial-failure]");

        var withoutPrinciples = Catalog.Load(root);
        Assert.DoesNotContain("Principles:", new Academy(withoutPrinciples, root).Task(Assert.Single(withoutPrinciples.Challenges)));

        File.WriteAllText(Path.Combine(root, "principles.yaml"),
            "principles: [{ id: partial-failure, title: Partial failure is normal }]");
        var withPrinciples = Catalog.Load(root);
        Assert.Contains("- Partial failure is normal", new Academy(withPrinciples, root).Task(Assert.Single(withPrinciples.Challenges)));
    }
}

public class MaterializerTests
{
    [Fact]
    public void SwitchingReplacesOnlyFilesTheLearnerDidntChange()
    {
        // A two-challenge track: the second one ships a new Shared.cs and a new fixture file.
        var dir = Repo.TempDir();
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, path))!);
            File.WriteAllText(Path.Combine(dir, path), text);
        }
        Write("app/Shared.cs", "app\nfile\n");
        Write("app/Mine.cs", "app");
        Write("app/AcademyFixtures.cs", "fixtures 1");
        Write("app/Bazaar.Supplier/Program.cs", "fixture project");
        Write("one/solution/Mine.cs", "reference");
        Write("two/starter/Shared.cs", "two");
        Write("two/starter/Mine.cs", "two");
        Write("two/starter/AcademyFixtures.cs", "fixtures 2");
        var track = new Track { Directory = dir };
        var one = new Challenge { Id = "one", Track = track, Directory = Path.Combine(dir, "one") };
        var two = new Challenge { Id = "two", Track = track, Directory = Path.Combine(dir, "two") };
        track.Challenges = [one, two];

        var workspace = Repo.TempDir();
        Materializer.Starter(one, workspace);
        File.WriteAllText(Path.Combine(workspace, "Shared.cs"), "app\r\nfile\r\n");
        File.WriteAllText(Path.Combine(workspace, "Mine.cs"), "learner's own");
        File.WriteAllText(Path.Combine(workspace, "AcademyFixtures.cs"), "edited anyway");
        File.WriteAllText(Path.Combine(workspace, "Bazaar.Supplier", "Program.cs"), "edited anyway");
        var (added, differing) = Materializer.AddProvidedFiles(two, workspace);

        Assert.Equal("two", File.ReadAllText(Path.Combine(workspace, "Shared.cs")));
        Assert.Contains("Shared.cs", added);
        Assert.Equal("learner's own", File.ReadAllText(Path.Combine(workspace, "Mine.cs")));
        Assert.Equal(["Mine.cs"], differing);
        Assert.Equal("fixtures 2", File.ReadAllText(Path.Combine(workspace, "AcademyFixtures.cs")));
        Assert.Equal("fixture project", File.ReadAllText(Path.Combine(workspace, "Bazaar.Supplier", "Program.cs")));
        // Newer than any build output, so an incremental build doesn't skip it.
        Assert.True(File.GetLastWriteTimeUtc(Path.Combine(workspace, "AcademyFixtures.cs")) > DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public void StarterIncludesEarlierSolutionsButNotItsOwn()
    {
        var catalog = Catalog.Load(Repo.Curriculum);
        var second = catalog.FindChallenge("basics-service-defaults")!;
        var dir = Repo.TempDir();

        Materializer.Starter(second, dir);

        Assert.True(File.Exists(Path.Combine(dir, "Bazaar.AppHost", "AppHost.cs")));
        Assert.False(Directory.Exists(Path.Combine(dir, "Bazaar.ServiceDefaults")));

        Materializer.Solution(second, dir);
        Assert.True(Directory.Exists(Path.Combine(dir, "Bazaar.ServiceDefaults")));
    }

    [Fact]
    public void StartCreatesWorkspaceThenSwitchesWithoutTouchingCode()
    {
        var catalog = Catalog.Load(Repo.Curriculum);
        var cwd = Repo.TempDir();
        var academy = new Academy(catalog, cwd);

        var (ok, _) = academy.Start("basics-add-apphost", null, reset: false);
        Assert.True(ok);
        var root = Path.Combine(cwd, LearnerWorkspace.DefaultFolder);
        Assert.Equal("basics-add-apphost", LearnerWorkspace.Find(root)!.ChallengeId);

        var program = Path.Combine(root, "Bazaar.Api", "Program.cs");
        File.WriteAllText(program, "// mine");
        var inside = new Academy(catalog, root);
        Assert.True(inside.Start("basics-service-defaults", null, reset: false).Ok);
        Assert.Equal("// mine", File.ReadAllText(program));
        Assert.Equal("basics-service-defaults", inside.CurrentChallenge!.Id);

        var (reset, message) = inside.Start("basics-service-defaults", null, reset: true);
        Assert.True(reset, message);
        var backup = Assert.Single(Directory.GetDirectories(Path.Combine(root, ".aspire-academy"), "backup-*"));
        Assert.Contains(Repo.ComparablePath(backup), Repo.ComparablePath(message), Repo.PathComparison);
        Assert.Equal("// mine", File.ReadAllText(Path.Combine(backup, "Bazaar.Api", "Program.cs")));
        Assert.NotEqual("// mine", File.ReadAllText(program));
        Assert.True(File.Exists(Path.Combine(root, "Bazaar.AppHost", "AppHost.cs")));
        Assert.Single(AppHostLocator.Find(root));
    }

    [Fact]
    public void ANewTrackGetsItsOwnFolder()
    {
        var catalog = Catalog.Load(Repo.Curriculum);
        var parent = Repo.TempDir();
        var root = Path.Combine(parent, "bazaar");
        Assert.True(new Academy(catalog, parent).Start("basics-parameters", "bazaar", reset: false).Ok);

        var (ok, message) = new Academy(catalog, root).Start("config-endpoints", null, reset: false);

        Assert.True(ok, message);
        var sibling = Path.Combine(parent, "bazaar-config");
        Assert.Equal("config-endpoints", LearnerWorkspace.At(sibling)!.ChallengeId);
        Assert.Equal("basics-parameters", LearnerWorkspace.At(root)!.ChallengeId);
        Assert.Contains(OperatingSystem.IsWindows() ? "Set-Location -LiteralPath '..\\bazaar-config'" : "cd '../bazaar-config'", message);

        // Going back to that track from the old folder reuses the same folder.
        Assert.Contains($"uses {Repo.ComparablePath(sibling)}",
            Repo.ComparablePath(new Academy(catalog, root).Start("config-secrets", null, reset: false).Message), Repo.PathComparison);
        Assert.Equal("config-secrets", LearnerWorkspace.At(sibling)!.ChallengeId);
    }

    [Fact]
    public void StartQuotesWorkspacePathsForTheShell()
    {
        var root = Repo.TempDir();
        var (ok, message) = new Academy(Catalog.Load(Repo.Curriculum), root)
            .Start("basics-add-apphost", "Ada's sandbox", reset: false);

        Assert.True(ok, message);
        Assert.Contains(OperatingSystem.IsWindows()
            ? "Set-Location -LiteralPath 'Ada''s sandbox'"
            : "cd 'Ada'\\''s sandbox'", message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DoesNotWriteThroughLinkedDestinationFolders(bool switching)
    {
        var curriculum = Repo.TempDir();
        var track = new Track { Directory = curriculum };
        var challenge = new Challenge { Id = "fixture", Track = track, Directory = Path.Combine(curriculum, "fixture") };
        track.Challenges = [challenge];
        var fixture = Path.Combine(challenge.StarterDirectory, "service");
        Directory.CreateDirectory(fixture);
        File.WriteAllText(Path.Combine(fixture, "AcademyFixtures.cs"), "starter");
        var workspace = Repo.TempDir();
        var outside = Repo.TempDir();
        var untouched = Path.Combine(outside, "AcademyFixtures.cs");
        File.WriteAllText(untouched, "keep");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(workspace, "service"), outside);
        }
        catch (IOException e) when (OperatingSystem.IsWindows() && (e.HResult & 0xffff) == 1314)
        {
            return; // Windows developer mode or SeCreateSymbolicLinkPrivilege is required.
        }

        var error = Assert.Throws<IOException>(() =>
        {
            if (switching)
            {
                Materializer.AddProvidedFiles(challenge, workspace);
            }
            else
            {
                Materializer.Starter(challenge, workspace);
            }
        });

        Assert.Contains("symbolic link or reparse point", error.Message);
        Assert.Equal("keep", File.ReadAllText(untouched));
    }

    [Fact]
    public void SwitchingAddsProvidedFilesWithoutOverwriting()
    {
        var catalog = Catalog.Load(Repo.Curriculum);
        var root = Path.Combine(Repo.TempDir(), "bazaar");
        var redis = catalog.FindChallenge("integrations-redis")!;
        Materializer.Solution(redis, root);
        new LearnerWorkspace { Root = root, ChallengeId = redis.Id }.Save();
        var apiProject = Path.Combine(root, "Bazaar.Api", "Bazaar.Api.csproj");
        File.AppendAllText(apiProject, "<!-- mine -->");

        var (ok, message) = new Academy(catalog, root).Start("integrations-messaging", null, reset: false);

        Assert.True(ok);
        Assert.True(File.Exists(Path.Combine(root, "Bazaar.Worker", "OrderWorker.cs")));
        Assert.EndsWith("<!-- mine -->", File.ReadAllText(apiProject));
        Assert.Contains("Bazaar.Worker", message);
    }

    [Fact]
    public void ResetWithDirNeverTouchesTheParentWorkspace()
    {
        var catalog = Catalog.Load(Repo.Curriculum);
        var cwd = Repo.TempDir();
        Assert.True(new Academy(catalog, cwd).Start("basics-add-apphost", null, reset: false).Ok);
        var root = Path.Combine(cwd, "bazaar");
        File.WriteAllText(Path.Combine(root, "mine.txt"), "keep me");

        var (ok, _) = new Academy(catalog, root).Start("basics-add-apphost", "comparison", reset: true);

        Assert.True(ok);
        Assert.True(File.Exists(Path.Combine(root, "mine.txt")));
        Assert.True(File.Exists(Path.Combine(root, "comparison", "Bazaar.Api", "Program.cs")));
    }

    [Fact]
    public void StartRefusesNonEmptyFolder()
    {
        var cwd = Repo.TempDir();
        Directory.CreateDirectory(Path.Combine(cwd, "bazaar"));
        File.WriteAllText(Path.Combine(cwd, "bazaar", "x.txt"), "");
        var (ok, message) = new Academy(Catalog.Load(Repo.Curriculum), cwd).Start("basics-add-apphost", null, reset: false);
        Assert.False(ok);
        Assert.Contains("isn't an Aspire Academy workspace", message);
    }

    [Fact]
    public void StatusAndStartSelectTheFirstUnfinishedChallengeInTheCurrentTrack()
    {
        var catalog = Catalog.Load(Repo.Curriculum);
        var root = Repo.TempDir();
        new LearnerWorkspace { Root = root, ChallengeId = "config-secrets" }.Save();
        var academy = new Academy(catalog, root);

        Assert.EndsWith("Run: aspire-academy start config-endpoints", academy.Status());
        var (ok, message) = academy.Start(null, null, reset: false);
        Assert.True(ok, message);
        Assert.Equal("config-endpoints", academy.CurrentChallenge!.Id);
    }
}

public class AppHostLocatorTests
{
    [Fact]
    public void RetargetsAspirePackagesOnly()
    {
        var dir = Directory.CreateTempSubdirectory("aa-retarget-").FullName;
        var csproj = Path.Combine(dir, "App.csproj");
        File.WriteAllText(csproj, """
            <Project><ItemGroup>
              <PackageReference Include="Aspire.Hosting.AppHost" Version="17.0.1" />
              <PackageReference Include="Aspire.Hosting.Redis"   Version="17.0.1" />
              <PackageReference Include="Npgsql" Version="9.0.0" />
              <PackageReference Include="Aspire.Unrelated.Experimental" Version="1.2.3" />
            </ItemGroup></Project>
            """);
        Verifier.RetargetAspire(dir, "17.1.0");
        var text = File.ReadAllText(csproj);
        Assert.Equal(2, text.Split("17.1.0").Length - 1);
        Assert.Contains("Version=\"9.0.0\"", text);
        Assert.Contains("Version=\"1.2.3\"", text);
        Assert.Equal("17.1.0", AppHostLocator.TryRead(csproj)!.AspireVersion);
    }

    [Fact]
    public void MissingLanguageToolsAreReportedTogetherBeforeBuild()
    {
        var path = Write(Repo.TempDir(), "App.csproj", """
            <Project><ItemGroup>
              <PackageReference Include="Aspire.Hosting.JavaScript" />
              <PackageReference Include="Aspire.Hosting.Python" />
            </ItemGroup></Project>
            """);
        Assert.Equal("Required AppHost tools not found on PATH: npm, python3.", ChallengeGrader.MissingLanguageTool(path, tool => tool == "node"));
        Assert.Null(ChallengeGrader.MissingLanguageTool(path, tool => tool is "node" or "npm" or "python"));
    }

    [Fact]
    public void DriftEvidenceExcludesInfrastructureFailures()
    {
        var build = new tool::AspireAcademy.Grader.Runner.CheckResult("builds", "Builds", true, null, null);
        var failure = new tool::AspireAcademy.Grader.Runner.CheckResult("checks", "Checks", false, "Unexpected result", null);
        Assert.True(new Verifier.Outcome("c", "solution", true, new("c", [build, failure])).IsGradingDeviation);
        Assert.False(new Verifier.Outcome("c", "solution", true, new("c", [build, failure with { InfrastructureFailure = true }])).IsGradingDeviation);
        Assert.False(new Verifier.Outcome("c", "solution", true, new("c", [build, failure with { Id = "preflight" }])).IsGradingDeviation);
    }

    static string Write(string dir, string name, string xml)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, xml);
        return path;
    }

    [Fact]
    public void ReadsPackageStyleAppHost()
    {
        var path = Write(Repo.TempDir(), "My.AppHost.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Aspire.Hosting.AppHost" Version="17.0.1" /></ItemGroup></Project>""");
        var appHost = AppHostLocator.TryRead(path)!;
        Assert.Equal("17.0.1", appHost.AspireVersion);
        Assert.Equal("My.AppHost", appHost.AssemblyName);
    }

    [Fact]
    public void ReadsSdkStyleAppHost()
    {
        var path = Write(Repo.TempDir(), "Old.csproj",
            """<Project Sdk="Aspire.AppHost.Sdk/13.5.4"><PropertyGroup><AssemblyName>Custom</AssemblyName></PropertyGroup></Project>""");
        var appHost = AppHostLocator.TryRead(path)!;
        Assert.Equal("13.5.4", appHost.AspireVersion);
        Assert.Equal("Custom", appHost.AssemblyName);
    }

    [Fact]
    public void ReadsCentralPackageVersion()
    {
        var root = Repo.TempDir();
        Write(root, "Directory.Packages.props",
            """<Project><ItemGroup><PackageVersion Include="Aspire.Hosting.AppHost" Version="17.1.0" /></ItemGroup></Project>""");
        var path = Write(Path.Combine(root, "src", "AppHost"), "AppHost.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Aspire.Hosting.AppHost" /></ItemGroup></Project>""");
        Assert.Equal("17.1.0", AppHostLocator.TryRead(path)!.AspireVersion);
    }

    [Fact]
    public void IgnoresOtherProjectsAndBuildOutput()
    {
        var root = Repo.TempDir();
        Write(Path.Combine(root, "Api"), "Api.csproj", """<Project Sdk="Microsoft.NET.Sdk.Web" />""");
        Write(Path.Combine(root, "AppHost", "bin"), "Copy.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Aspire.Hosting.AppHost" Version="17.0.1" /></ItemGroup></Project>""");
        Assert.Empty(AppHostLocator.Find(root));
    }

    [Fact]
    public async Task MissingAppHostFailsWithHint()
    {
        var challenge = Catalog.Load(Repo.Curriculum).FindChallenge("basics-add-apphost")!;
        var report = await ChallengeGrader.GradeAsync(challenge, Repo.TempDir());
        var result = Assert.Single(report.Results);
        Assert.False(result.Passed);
        Assert.Contains("aspire", result.Hint);
    }

    [Fact]
    public void SummarizesBuildErrors()
    {
        var output = """
            Restore complete
            /w/AppHost.cs(3,1): error CS0103: The name 'buildr' does not exist in the current context [/w/AppHost.csproj]
            /w/AppHost.cs(3,1): error CS0103: The name 'buildr' does not exist in the current context [/w/AppHost.csproj]
            """;
        Assert.Equal("/w/AppHost.cs(3,1): error CS0103: The name 'buildr' does not exist in the current context", ChallengeGrader.SummarizeBuildErrors(output));
    }
}

// Slow: builds and starts every reference and wrong solution. Run with --filter Category=Challenges.
[Trait("Category", "Challenges")]
public class ChallengeVerificationTests
{
    // CI runs one job per track by setting ASPIRE_ACADEMY_TRACK.
    public static TheoryData<string> ChallengeIds() =>
    [
        .. Catalog.Load(Repo.Curriculum).Tracks
            .Where(t => Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_TRACK") is not { Length: > 0 } only || t.Id == only)
            .SelectMany(t => t.Challenges)
            .Select(c => c.Id),
    ];

    [Theory]
    [MemberData(nameof(ChallengeIds))]
    public async Task SolutionPassesAndWrongSolutionsFail(string id)
    {
        var challenge = Catalog.Load(Repo.Curriculum).FindChallenge(id)!;
        var outcomes = await Verifier.VerifyAsync(challenge);
        if (Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_DRIFT_RESULTS") is { Length: > 0 } evidence)
        {
            foreach (var deviation in outcomes.Where(o => o.IsGradingDeviation))
            {
                var line = System.Text.Json.JsonSerializer.Serialize(new
                {
                    kind = "grading-deviation",
                    challenge = deviation.Challenge,
                    variant = deviation.Variant,
                    expectedPass = deviation.ExpectedPass,
                    expectedFailures = deviation.MustFail,
                    actualFailures = deviation.Report.Results.Where(r => !r.Passed && !r.Skipped).Select(r => r.Id),
                });
                await File.AppendAllTextAsync(evidence, line + Environment.NewLine);
            }
        }
        Assert.All(outcomes, o => Assert.True(o.Ok,
            $"{o.Variant} expected {(o.ExpectedPass ? "pass" : "fail")}: {string.Join("; ", o.Report.Results.Select(r => $"{r.Id}={r.Passed} {r.Message}"))}"));
    }
}
