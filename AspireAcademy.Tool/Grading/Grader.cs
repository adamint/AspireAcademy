using System.Diagnostics;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AspireAcademy.Grader.Runner;
using AspireAcademy.Tool.Curriculum;

namespace AspireAcademy.Tool.Grading;

public sealed record GradeReport(string ChallengeId, List<CheckResult> Results)
{
    public bool Passed => Results.Count > 0 && Results.All(r => r.Passed);

    public string? SyncNote { get; set; }
}

public sealed record AppHostProject(string ProjectPath, string AssemblyName, string AspireVersion);

public sealed class InvalidProjectFileException(string path, string reason) : Exception($"{path} isn't valid XML: {reason}")
{
    public string ProjectPath { get; } = path;
}

public static partial class AppHostLocator
{
    public const string DefaultAspireVersion = "17.0.1";

    static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules", ".git", ".vs" };

    public static List<AppHostProject> Find(string root)
    {
        var found = new List<AppHostProject>();
        Walk(new DirectoryInfo(root), found);
        return found;
    }

    static void Walk(DirectoryInfo dir, List<AppHostProject> found)
    {
        foreach (var project in dir.GetFiles("*.csproj"))
        {
            AppHostProject? appHost;
            try
            {
                appHost = TryRead(project.FullName);
            }
            catch (System.Xml.XmlException e)
            {
                throw new InvalidProjectFileException(project.FullName, e.Message);
            }
            if (appHost is not null)
            {
                found.Add(appHost);
            }
        }
        // Linked directories are skipped: they can loop back on themselves or show the same AppHost twice.
        foreach (var child in dir.GetDirectories().Where(d => !Skipped.Contains(d.Name) && d.LinkTarget is null))
        {
            Walk(child, found);
        }
    }

    public static AppHostProject? TryRead(string projectPath)
    {
        var xml = XDocument.Load(projectPath);
        string? version = null;

        // Aspire 17: <PackageReference Include="Aspire.Hosting.AppHost" Version="17.0.1" />.
        // Older AppHosts: <Project Sdk="Aspire.AppHost.Sdk/13.5.4"> or <Sdk Name="Aspire.AppHost.Sdk" Version="..." />.
        var packageReference = xml.Descendants("PackageReference")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("Include"), "Aspire.Hosting.AppHost", StringComparison.OrdinalIgnoreCase));
        var isAppHost = packageReference is not null;
        version = (string?)packageReference?.Attribute("Version") ?? packageReference?.Element("Version")?.Value;

        var match = SdkPattern().Match(xml.Root?.Attribute("Sdk")?.Value ?? "");
        if (match.Success)
        {
            isAppHost = true;
            version ??= match.Groups[1].Success ? match.Groups[1].Value : null;
        }
        foreach (var sdk in xml.Descendants("Sdk").Where(e => (string?)e.Attribute("Name") == "Aspire.AppHost.Sdk"))
        {
            isAppHost = true;
            version ??= (string?)sdk.Attribute("Version");
        }
        if (!isAppHost)
        {
            return null;
        }

        version ??= CentralPackageVersion(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, "Aspire.Hosting.AppHost");
        var assemblyName = xml.Descendants("AssemblyName").FirstOrDefault()?.Value
            ?? Path.GetFileNameWithoutExtension(projectPath);
        return new AppHostProject(Path.GetFullPath(projectPath), assemblyName, version ?? DefaultAspireVersion);
    }

    static string? CentralPackageVersion(string directory, string package)
    {
        for (var dir = new DirectoryInfo(directory); dir is not null; dir = dir.Parent)
        {
            var props = Path.Combine(dir.FullName, "Directory.Packages.props");
            if (File.Exists(props))
            {
                return XDocument.Load(props).Descendants("PackageVersion")
                    .FirstOrDefault(e => string.Equals((string?)e.Attribute("Include"), package, StringComparison.OrdinalIgnoreCase))
                    ?.Attribute("Version")?.Value;
            }
        }
        return null;
    }

    [GeneratedRegex(@"Aspire\.AppHost\.Sdk(?:/([^;\s]+))?")]
    private static partial Regex SdkPattern();
}

public static partial class ChallengeGrader
{
    public static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(5);

    public static async Task<GradeReport> GradeAsync(Challenge challenge, string root, Action<string>? progress = null, CancellationToken ct = default)
    {
        var results = new List<CheckResult>();
        List<AppHostProject> appHosts;
        try
        {
            appHosts = AppHostLocator.Find(root);
        }
        catch (InvalidProjectFileException e)
        {
            results.Add(new CheckResult("apphost", "Has an AppHost project", false, e.Message,
                $"Fix the XML in {Path.GetRelativePath(root, e.ProjectPath)}. A missing closing tag is the usual cause."));
            return new GradeReport(challenge.Id, results);
        }
        if (appHosts.Count != 1)
        {
            var message = appHosts.Count == 0
                ? $"No AppHost project found under {root}."
                : $"Found {appHosts.Count} AppHost projects. Keep one per workspace: {string.Join(", ", appHosts.Select(a => Path.GetRelativePath(root, a.ProjectPath)))}.";
            results.Add(new CheckResult("apphost", "Has an AppHost project", false, message,
                "Run `aspire init` in the workspace to create one."));
            return new GradeReport(challenge.Id, results);
        }

        var appHost = appHosts[0];
        if (appHost.AspireVersion.Contains("$(") || appHost.AssemblyName.Contains("$("))
        {
            results.Add(new CheckResult("apphost", "Has an AppHost project", false,
                $"{Path.GetFileName(appHost.ProjectPath)} sets its Aspire version or assembly name with an MSBuild property, which the grader can't evaluate.",
                "Use a literal version on the Aspire.Hosting.AppHost PackageReference (for example Version=\"17.0.1\") and a literal AssemblyName."));
            return new GradeReport(challenge.Id, results);
        }
        results.Add(new CheckResult("apphost", "Has an AppHost project", true, null, null));

        // The CLI and the MCP server share one check project per AppHost, so only one check runs at a time.
        await using var checkLock = await LockCheckProjectAsync(appHost, () => progress?.Invoke("Waiting for another check of this AppHost to finish..."), ct);
        progress?.Invoke($"Building {Path.GetFileName(appHost.ProjectPath)} (Aspire {appHost.AspireVersion})...");
        var checkDir = GenerateCheckProject(appHost);
        var build = await RunDotnetAsync(checkDir, ["build", "Check.csproj", "-nologo", "-v", "q", "-clp:NoSummary"], BuildTimeout, ct);
        if (build.ExitCode != 0)
        {
            results.Add(new CheckResult("builds", "The app builds", false, SummarizeBuildErrors(build.Output),
                "Run `dotnet build` on the AppHost to see the full output."));
            return new GradeReport(challenge.Id, results);
        }
        results.Add(new CheckResult("builds", "The app builds", true, null, null));

        var request = new CheckRequest
        {
            Checks = [.. challenge.Checks.Where(c => c.Type != CheckTypes.Tests)],
            Parameters = challenge.Parameters,
            Mode = challenge.Mode,
        };
        var requestPath = Path.Combine(checkDir, "request.json");
        var resultsPath = Path.Combine(checkDir, "results.json");
        File.Delete(resultsPath);
        await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request, RunnerJson.Options), ct);

        progress?.Invoke(challenge.Checks.Any(c => c.IsRuntime) ? "Starting the app and running checks..." : "Running checks...");
        var run = await RunDotnetAsync(checkDir, ["run", "--no-build", "--project", "Check.csproj", "--", requestPath, resultsPath], RunTimeout, ct);
        if (!File.Exists(resultsPath))
        {
            results.Add(new CheckResult("loads", "The AppHost loads", false, LastLines(run.Output, 15),
                "The AppHost threw while building its model. Run it with `aspire run` to see the error."));
            return new GradeReport(challenge.Id, results);
        }

        results.AddRange(JsonSerializer.Deserialize<List<CheckResult>>(await File.ReadAllTextAsync(resultsPath, ct), RunnerJson.Options) ?? []);

        foreach (var check in challenge.Checks.Where(c => c.Type == CheckTypes.Tests))
        {
            progress?.Invoke($"Running your tests ({check.Path})...");
            results.Add(await TestCheck.RunAsync(check, challenge, root, progress, ct));
        }
        return new GradeReport(challenge.Id, results);
    }

    static string CheckDirectory(AppHostProject appHost) =>
        Path.Combine(Path.GetTempPath(), "aspire-academy",
            $"check-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(appHost.ProjectPath)))[..12]}");

    static async Task<FileStream> LockCheckProjectAsync(AppHostProject appHost, Action onWait, CancellationToken ct)
    {
        var dir = CheckDirectory(appHost);
        Directory.CreateDirectory(dir);
        var waited = false;
        var deadline = DateTimeOffset.UtcNow + BuildTimeout + RunTimeout + TestCheck.Timeout;
        while (true)
        {
            try
            {
                return new FileStream(Path.Combine(dir, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTimeOffset.UtcNow < deadline)
            {
                if (!waited)
                {
                    onWait();
                    waited = true;
                }
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
    }

    // The check project lives in the temp dir so the learner's Directory.Build.props, central package
    // management and solution files don't affect it.
    public static string GenerateCheckProject(AppHostProject appHost)
    {
        var dir = CheckDirectory(appHost);
        Directory.CreateDirectory(dir);

        WriteIfChanged(Path.Combine(dir, "Directory.Build.props"), "<Project />\n");
        WriteIfChanged(Path.Combine(dir, "Directory.Build.targets"), "<Project />\n");
        WriteIfChanged(Path.Combine(dir, "Directory.Packages.props"),
            "<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>\n");
        WriteIfChanged(Path.Combine(dir, "Check.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
                <NoWarn>$(NoWarn);NU1902;NU1903;CS1591</NoWarn>
                <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Aspire.Hosting.Testing" Version="{SecurityElement.Escape(appHost.AspireVersion)}" />
                <ProjectReference Include="{SecurityElement.Escape(appHost.ProjectPath)}" />
              </ItemGroup>
            </Project>
            """);
        WriteIfChanged(Path.Combine(dir, "Program.cs"), $$"""
            var appHost = System.Reflection.Assembly.Load("{{appHost.AssemblyName}}").EntryPoint!.DeclaringType!;
            return await AspireAcademy.Grader.Runner.CheckRunner.RunAsync(appHost, args[0], args[1]);
            """);

        var assembly = typeof(ChallengeGrader).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("runner/", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            WriteIfChanged(Path.Combine(dir, name["runner/".Length..]), reader.ReadToEnd());
        }
        return dir;
    }

    // Keeps timestamps stable so incremental builds stay fast between checks.
    static void WriteIfChanged(string path, string content)
    {
        if (!File.Exists(path) || File.ReadAllText(path) != content)
        {
            File.WriteAllText(path, content);
        }
    }

    public static string SummarizeBuildErrors(string output)
    {
        var errors = output.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Contains(": error ", StringComparison.Ordinal))
            .Select(l => BuildErrorProjectSuffix().Replace(l, ""))
            .Distinct()
            .Take(8)
            .ToList();
        return errors.Count > 0 ? string.Join("\n", errors) : LastLines(output, 15);
    }

    static string LastLines(string output, int count) =>
        string.Join("\n", output.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).TakeLast(count));

    [GeneratedRegex(@"\s*\[[^\]]+\.csproj\]$")]
    private static partial Regex BuildErrorProjectSuffix();

    internal static async Task<(int ExitCode, string Output)> RunDotnetAsync(string workingDirectory, string[] args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }
        // English output keeps build error parsing predictable.
        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        psi.Environment["DOTNET_NOLOGO"] = "1";

        using var process = Process.Start(psi)!;
        var output = new StringBuilder();
        var stdout = PumpAsync(process.StandardOutput, output);
        var stderr = PumpAsync(process.StandardError, output);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            output.AppendLine($"Timed out after {timeout.TotalMinutes:0} minutes.");
            return (-1, output.ToString());
        }
        try
        {
            // A child process (an app the AppHost started, say) can keep the pipes open after dotnet exits.
            await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
        catch (TimeoutException)
        {
        }
        lock (output)
        {
            return (process.ExitCode, output.ToString());
        }
    }

    static async Task PumpAsync(StreamReader reader, StringBuilder output)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            lock (output)
            {
                output.AppendLine(line);
            }
        }
    }
}
