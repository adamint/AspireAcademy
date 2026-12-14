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
    public bool Passed => !Quick && Results.Count > 0 && Results.All(r => r.Passed);
    public bool Quick { get; init; }
    public GradeTimings Timings { get; } = new();
    public List<string> Warnings { get; } = [];

    public string? SyncNote { get; set; }
}

public sealed class GradeTimings
{
    public TimeSpan Build { get; internal set; }
    public TimeSpan Model { get; internal set; }
    public TimeSpan Start { get; internal set; }
    public TimeSpan Runtime { get; internal set; }
    public TimeSpan Tests { get; internal set; }
}

public sealed record AppHostProject(string ProjectPath, string AssemblyName, string AspireVersion);

public sealed class InvalidProjectFileException(string path, string reason) : Exception($"{path} isn't valid XML: {reason}")
{
    public string ProjectPath { get; } = path;
}

public static partial class AppHostLocator
{
    public const string DefaultAspireVersion = "17.0.1";

    static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
        { "bin", "obj", "node_modules", ".git", ".vs", ".venv", "venv", "__pycache__", ".aspire", ".aspire-academy" };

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

    public static async Task<GradeReport> GradeAsync(Challenge challenge, string root, Action<string>? progress = null, CancellationToken ct = default, bool quick = false)
        => await GradeAsync(challenge, root, progress, ct, quick, verify: false);

    internal static async Task<GradeReport> GradeAsync(Challenge challenge, string root, Action<string>? progress, CancellationToken ct, bool quick, bool verify)
    {
        var results = new List<CheckResult>();
        var report = new GradeReport(challenge.Id, results) { Quick = quick };
        if (challenge.Mode is not (CheckModes.Run or CheckModes.Publish or CheckModes.Deploy))
        {
            results.Add(new("mode", "Supported grading mode", false, $"Unknown grading mode '{challenge.Mode}'.", null));
            return report;
        }
        var unknown = challenge.Checks.Where(check => !CheckTypes.All.Contains(check.Type)).ToList();
        if (unknown.Count > 0)
        {
            results.AddRange(unknown.Select(check => new CheckResult(check.Id, check.Name, false, $"Unknown check type '{check.Type}'.", check.Hint)));
            return report;
        }
        List<AppHostProject> appHosts;
        try
        {
            appHosts = AppHostLocator.Find(root);
        }
        catch (InvalidProjectFileException e)
        {
            results.Add(new CheckResult("apphost", "Has an AppHost project", false, e.Message,
                $"Fix the XML in {Path.GetRelativePath(root, e.ProjectPath)}. A missing closing tag is the usual cause."));
            return report;
        }
        if (appHosts.Count != 1)
        {
            var message = appHosts.Count == 0
                ? $"No AppHost project found under {root}."
                : $"Found {appHosts.Count} AppHost projects. Keep one per workspace: {string.Join(", ", appHosts.Select(a => Path.GetRelativePath(root, a.ProjectPath)))}.";
            results.Add(new CheckResult("apphost", "Has an AppHost project", false, message,
                "Run `aspire init` in the workspace to create one."));
            return report;
        }

        var appHost = appHosts[0];
        if (appHost.AspireVersion.Contains("$(") || appHost.AssemblyName.Contains("$("))
        {
            results.Add(new CheckResult("apphost", "Has an AppHost project", false,
                $"{Path.GetFileName(appHost.ProjectPath)} sets its Aspire version or assembly name with an MSBuild property, which the grader can't evaluate.",
                "Use a literal version on the Aspire.Hosting.AppHost PackageReference (for example Version=\"17.0.1\") and a literal AssemblyName."));
            return report;
        }
        results.Add(new CheckResult("apphost", "Has an AppHost project", true, null, null));
        if (!quick && await GetCliWarningAsync(root, appHost.AspireVersion, ct) is { } warning)
        {
            report.Warnings.Add(warning);
        }
        if (!quick && MissingLanguageTool(appHost.ProjectPath) is { } prerequisite)
        {
            results.Add(new("preflight", "Language tools", false, prerequisite, null));
            return report;
        }

        // The CLI and the MCP server share one check project per AppHost, so only one check runs at a time.
        await using var checkLock = await LockCheckProjectAsync(appHost, () => progress?.Invoke("Waiting for another check of this AppHost to finish..."), ct);
        ExpireCheckProjects();
        progress?.Invoke($"Building {Path.GetFileName(appHost.ProjectPath)} (Aspire {appHost.AspireVersion})...");
        var clock = Stopwatch.StartNew();
        var checkDir = GenerateCheckProject(appHost);
        var build = await RunDotnetAsync(checkDir, ["build", "Check.csproj", "-nologo", "-v", "q", "-clp:NoSummary"], BuildTimeout, ct);
        report.Timings.Build = clock.Elapsed;
        if (build.ExitCode != 0)
        {
            results.Add(new CheckResult("builds", "The app builds", false, SummarizeBuildErrors(build.Output),
                "Run `dotnet build` on the AppHost to see the full output."));
            return report;
        }
        results.Add(new CheckResult("builds", "The app builds", true, null, null));

        var cancellationPath = Path.Combine(checkDir, "cancel");
        var request = new CheckRequest
        {
            Checks = [.. challenge.Checks.Where(c => c.Type != CheckTypes.Tests)],
            Parameters = challenge.Parameters,
            Mode = challenge.Mode,
            Quick = quick,
            Verify = verify,
            RuntimeTimeoutSeconds = challenge.Mode == CheckModes.Deploy ? 210 : 90,
            CancellationPath = cancellationPath,
        };
        var requestPath = Path.Combine(checkDir, "request.json");
        var resultsPath = Path.Combine(checkDir, "results.json");
        try
        {
            File.Delete(resultsPath);
            File.Delete(cancellationPath);
            File.Delete(requestPath);
            var requestOptions = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
            {
                requestOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }
            await using (var stream = new FileStream(requestPath, requestOptions))
            {
                await JsonSerializer.SerializeAsync(stream, request, RunnerJson.Options, ct);
            }
            progress?.Invoke(!quick && challenge.Checks.Any(c => c.IsRuntime) ? "Checking the model, then starting the app..." : "Running checks...");
            var checker = Path.Combine(checkDir, "bin", "Debug", "net10.0", "Check.dll");
            var run = await RunProcessAsync("dotnet", checkDir, [checker, requestPath, resultsPath], RunTimeout, ct,
                cancellationPath, TimeSpan.FromSeconds(challenge.Mode == CheckModes.Deploy ? 48 : 35));
            if (!File.Exists(resultsPath))
            {
                results.Add(new("loads", "The AppHost loads", false, run.ExitCode == -1 ? "The grader timed out loading or running the app." : "The grader didn't get results from the AppHost.",
                    "Run `aspire run` to see the error."));
                return report;
            }
            var runner = JsonSerializer.Deserialize<RunnerReport>(await File.ReadAllTextAsync(resultsPath, ct), RunnerJson.Options);
            if (runner is not null)
            {
                results.AddRange(runner.Results);
                report.Warnings.AddRange(runner.Warnings);
                report.Timings.Model = runner.Model;
                report.Timings.Start = runner.Start;
                report.Timings.Runtime = runner.Runtime;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (File.Exists(resultsPath) && JsonSerializer.Deserialize<RunnerReport>(await File.ReadAllTextAsync(resultsPath), RunnerJson.Options) is { } interrupted)
            {
                foreach (var cleanupMessage in interrupted.Warnings.Concat(interrupted.Results.Where(r => r.Id == "cleanup").Select(r => r.Message!)))
                    progress?.Invoke(cleanupMessage);
            }
            throw;
        }
        finally
        {
            File.Delete(requestPath);
            File.Delete(resultsPath);
            File.Delete(cancellationPath);
        }
        clock.Restart();
        foreach (var check in challenge.Checks.Where(c => c.Type == CheckTypes.Tests))
        {
            if (quick || results.Any(r => r.Id == "preflight" || r.Skipped))
            {
                results.Add(new(check.Id, check.Name, false, quick ? "Skipped: quick check runs only model checks" : "Skipped: earlier checks failed", null) { Skipped = true });
                continue;
            }
            progress?.Invoke($"Running your tests ({check.Path})...");
            results.Add(await TestCheck.RunAsync(check, challenge, root, progress, ct));
        }
        report.Timings.Tests = clock.Elapsed;
        return report;
    }

    static async Task<string?> GetCliWarningAsync(string root, string required, CancellationToken ct)
    {
        try
        {
            var result = await RunProcessAsync("aspire", root, ["--version"], TimeSpan.FromSeconds(4), ct);
            var version = VersionNumber().Match(result.Output).Value;
            return result.ExitCode == 0 && Version.TryParse(version, out var installed) &&
                Version.TryParse(VersionNumber().Match(required).Value, out var package) && installed < package
                ? $"Aspire CLI {installed} is older than the AppHost package ({required}). Run `aspire update --self`."
                : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "The `aspire` CLI was not found on PATH. Install it to run and troubleshoot the AppHost.";
        }
    }

    public static string? MissingLanguageTool(string appHostProject, Func<string, bool>? installed = null)
    {
        installed ??= executable => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Any(dir => dir.Length != 0 && (File.Exists(Path.Combine(dir, executable)) ||
                OperatingSystem.IsWindows() && new[] { ".exe", ".cmd", ".bat" }.Any(ext => File.Exists(Path.Combine(dir, executable + ext)))));
        var packages = XDocument.Load(appHostProject).Descendants("PackageReference")
            .Select(e => (string?)e.Attribute("Include")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        if (packages.Contains("Aspire.Hosting.JavaScript") || packages.Contains("Aspire.Hosting.NodeJs"))
        {
            missing.AddRange(new[] { "node", "npm" }.Where(tool => !installed(tool)));
        }
        if (packages.Contains("Aspire.Hosting.Python") && !installed("python3") && !installed("python"))
        {
            missing.Add("python3");
        }
        return missing.Count == 0 ? null : $"Required AppHost tools not found on PATH: {string.Join(", ", missing)}.";
    }

    [GeneratedRegex(@"(?<!\d)\d+\.\d+\.\d+(?!\d)")]
    private static partial Regex VersionNumber();

    internal static string WorkDirectory =>
        Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_WORK_ROOT") ?? Path.Combine(Path.GetTempPath(), "aspire-academy");

    const string CacheVersion = "v2";

    static string CheckDirectory(AppHostProject appHost) =>
        Path.Combine(WorkDirectory, "check-cache",
            $"check-{CacheVersion}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(appHost.ProjectPath)))[..12]}");

    static async Task<FileStream> LockCheckProjectAsync(AppHostProject appHost, Action onWait, CancellationToken ct)
    {
        var dir = CheckDirectory(appHost);
        Directory.CreateDirectory(dir);
        var waited = false;
        // The OS releases the lock if the other check's process dies, so waiting until cancelled can't hang forever.
        while (true)
        {
            try
            {
                return new FileStream($"{dir}.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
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

    static void ExpireCheckProjects()
    {
        var cache = Path.Combine(WorkDirectory, "check-cache");
        foreach (var dir in new DirectoryInfo(cache).EnumerateDirectories("check-*"))
        {
            if (dir.LinkTarget is not null || dir.LastWriteTimeUtc >= DateTime.UtcNow.AddDays(-14))
            {
                continue;
            }
            TryDeleteCheckDirectory(dir.FullName);
        }
    }

    internal static void RemoveCheckProject(AppHostProject project) => TryDeleteCheckDirectory(CheckDirectory(project));

    static void TryDeleteCheckDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                using var checkLock = new FileStream($"{directory}.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // The check project lives in the temp dir so the learner's Directory.Build.props, central package
    // management and solution files don't affect it.
    public static string GenerateCheckProject(AppHostProject appHost)
    {
        var dir = CheckDirectory(appHost);
        Directory.CreateDirectory(dir);
        Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow);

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
                <FrameworkReference Include="Microsoft.AspNetCore.App" />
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
        => await RunProcessAsync("dotnet", workingDirectory, args, timeout, ct);

    static readonly HashSet<string> EnvironmentKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "HOME", "USER", "LOGNAME", "SHELL", "LANG", "LC_ALL", "TMP", "TEMP", "TMPDIR", "USERPROFILE", "APPDATA",
        "LOCALAPPDATA", "ProgramFiles", "ProgramFiles(x86)", "ProgramData", "SystemDrive", "SystemRoot", "windir", "ComSpec", "PATHEXT",
        "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM64", "DOTNET_HOST_PATH", "SDKMAN_DIR",
        "NUGET_SOURCE", "NUGET_PACKAGES", "NUGET_HTTP_CACHE_PATH", "NUGET_SCRATCH", "NUGET_PLUGINS_CACHE_PATH", "NPM_CONFIG_REGISTRY",
        "DOCKER_HOST", "DOCKER_CONTEXT", "DOCKER_CONFIG", "CONTAINER_HOST", "ASPIRE_CONTAINER_RUNTIME",
        "ASPIRE_ACADEMY_WORK_ROOT", "SSL_CERT_FILE", "SSL_CERT_DIR",
    };

    static async Task<(int ExitCode, string Output)> RunProcessAsync(string executable, string workingDirectory, string[] args, TimeSpan timeout, CancellationToken ct,
        string? cancellationPath = null, TimeSpan? exitGrace = null)
    {
        ct.ThrowIfCancellationRequested();
        var psi = new ProcessStartInfo(executable)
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
        foreach (var key in psi.Environment.Keys.Where(k => !EnvironmentKeys.Contains(k)).ToList())
        {
            psi.Environment.Remove(key);
        }
        // English output keeps build error parsing predictable.
        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        psi.Environment["DOTNET_NOLOGO"] = "1";

        using var process = Process.Start(psi)!;
        var output = new StringBuilder();
        using var pumping = new CancellationTokenSource();
        var pumps = Task.WhenAll(PumpAsync(process.StandardOutput, output, pumping.Token), PumpAsync(process.StandardError, output, pumping.Token));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            if (cancellationPath is not null && !process.HasExited)
            {
                try
                {
                    // Give the runner time to stop the AppHost or tear down its Compose project.
                    await File.WriteAllTextAsync(cancellationPath, "");
                    await process.WaitForExitAsync().WaitAsync(exitGrace!.Value);
                }
                catch (TimeoutException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException) when (process.HasExited) { }
            await DrainAsync(Task.WhenAll(process.WaitForExitAsync(), pumps), pumping);
            ct.ThrowIfCancellationRequested();
            lock (output)
            {
                output.AppendLine($"Timed out after {timeout.TotalSeconds:0} seconds.");
                return (-1, output.ToString());
            }
        }
        await DrainAsync(pumps, pumping);
        ct.ThrowIfCancellationRequested();
        lock (output)
        {
            return (process.ExitCode, output.ToString());
        }
    }

    static async Task DrainAsync(Task task, CancellationTokenSource pumping)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (TimeoutException)
        {
            pumping.Cancel();
            try { await task.WaitAsync(TimeSpan.FromSeconds(1)); }
            catch (TimeoutException) { }
        }
    }

    static async Task PumpAsync(StreamReader reader, StringBuilder output, CancellationToken ct)
    {
        const int maxTail = 128 * 1024;
        var buffer = new char[4096];
        try
        {
            for (int count; (count = await reader.ReadAsync(buffer, ct)) != 0;)
            {
                lock (output)
                {
                    output.Append(buffer, 0, count);
                    if (output.Length > maxTail)
                    {
                        output.Remove(0, output.Length - maxTail);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (IOException) { }
    }
}
