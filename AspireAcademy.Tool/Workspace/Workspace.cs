using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using AspireAcademy.Tool.Curriculum;
using AspireAcademy.Tool.Progress;

namespace AspireAcademy.Tool.Workspace;

// A learner's app folder, marked with .aspire-academy.json so the CLI and MCP server know the current challenge.
public sealed class LearnerWorkspace
{
    public const string MarkerFile = ".aspire-academy.json";
    public const string MetadataDirectory = ".aspire-academy";
    public const string DefaultFolder = "bazaar";

    public required string Root { get; init; }
    public string? ChallengeId { get; set; }

    // Only the folder itself, not its parents. Used for --dir, which names exactly where the workspace goes.
    public static LearnerWorkspace? At(string directory) =>
        File.Exists(Path.Combine(directory, MarkerFile)) ? Find(directory) : null;

    public static LearnerWorkspace? Find(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            var marker = Path.Combine(dir.FullName, MarkerFile);
            if (File.Exists(marker))
            {
                try
                {
                    var state = JsonSerializer.Deserialize<MarkerState>(File.ReadAllText(marker), JsonOptions)
                        ?? throw new JsonException("Expected a workspace object.");
                    return new LearnerWorkspace { Root = dir.FullName, ChallengeId = state.Challenge };
                }
                catch (JsonException e)
                {
                    throw new InvalidDataException($"Invalid workspace marker: {marker}", e);
                }
            }
        }
        return null;
    }

    public void Save() =>
        LocalProgress.WriteAtomically(WorkspacePaths.ForWrite(Root, MarkerFile),
            JsonSerializer.Serialize(new MarkerState { Challenge = ChallengeId }, JsonOptions), ownerOnly: false);

    sealed class MarkerState
    {
        public string? Challenge { get; set; }
    }

    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}

static class WorkspacePaths
{
    public static string FullPath(string root)
    {
        root = Path.GetFullPath(root);
        // macOS exposes its system temp directories via these root-level aliases.
        if (OperatingSystem.IsMacOS())
        {
            foreach (var alias in new[] { "/var", "/tmp" })
            {
                if ((root == alias || root.StartsWith($"{alias}/", StringComparison.Ordinal))
                    && new DirectoryInfo(alias).ResolveLinkTarget(false)?.FullName == $"/private{alias}")
                {
                    root = $"/private{root}";
                    break;
                }
            }
        }

        return root;
    }

    public static string ForWrite(string root, string? relative = null)
    {
        root = FullPath(root);
        var target = relative is null ? root : Path.GetFullPath(relative, root);
        var within = Path.GetRelativePath(root, target);
        if (relative is not null && (within == "." || Path.IsPathRooted(within) || within == ".."
            || within.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            throw new IOException($"Write target is outside the workspace: {target}");
        }

        for (string? path = target; path is not null; path = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)))
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException($"Can't write through a symbolic link or reparse point: {path}");
                }
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // New files and directories are allowed. Keep checking their ancestors.
            }
        }
        return target;
    }
}

public static class Materializer
{
    // Grader-owned fixture files (routes a challenge's checks drive). Learners don't edit them, so `start` always replaces them.
    public const string FixtureFileName = "AcademyFixtures.cs";
    static readonly HashSet<string> FixtureProjects = new(StringComparer.Ordinal)
        { "Bazaar.Supplier", "Bazaar.FakeModel" };

    static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
        { "bin", "obj", "node_modules", ".git", ".vs", LearnerWorkspace.MetadataDirectory };

    // Each challenge's starter/ (files it provides) and solution/ (what the learner changes) hold only what's new,
    // so the starter for challenge N is the track's app plus starters and solutions 1..N-1 plus starter N,
    // and the solution is that plus solution N.
    public static void Starter(Challenge challenge, string destination) =>
        Copy(destination, [.. Layers(challenge, includeOwnSolution: false)]);

    public static void Solution(Challenge challenge, string destination) =>
        Copy(destination, [.. Layers(challenge, includeOwnSolution: true)]);

    public static void Wrong(Challenge challenge, string wrongDirectory, string destination) =>
        Copy(destination, [.. Layers(challenge, includeOwnSolution: true), wrongDirectory]);

    static IEnumerable<string> Layers(Challenge challenge, bool includeOwnSolution)
    {
        yield return challenge.Track.AppDirectory;
        foreach (var earlier in challenge.Track.Challenges.TakeWhile(c => c != challenge))
        {
            yield return earlier.StarterDirectory;
            yield return earlier.SolutionDirectory;
        }
        yield return challenge.StarterDirectory;
        if (includeOwnSolution)
        {
            yield return challenge.SolutionDirectory;
        }
    }

    // Later layers overwrite files from earlier ones.
    public static void Copy(string destination, params string[] layers)
    {
        destination = WorkspacePaths.ForWrite(destination);
        Directory.CreateDirectory(destination);
        foreach (var layer in layers.Where(Directory.Exists))
        {
            CopyDirectory(layer, destination, "");
        }
    }

    static void CopyDirectory(string source, string root, string relative)
    {
        var destination = WorkspacePaths.ForWrite(root, relative.Length == 0 ? null : relative);
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
        {
            Replace(file, root, Path.Combine(relative, Path.GetFileName(file)), stamp: false);
        }
        foreach (var dir in Directory.GetDirectories(source))
        {
            var name = Path.GetFileName(dir);
            if (!SkippedDirectories.Contains(name))
            {
                CopyDirectory(dir, root, Path.Combine(relative, name));
            }
        }
    }

    // When an existing workspace switches to a challenge that ships provided files (its starter/ folder), copy in the
    // ones that are missing. A file the learner has is replaced only when it's still exactly a version we shipped
    // (the track's app, an earlier starter, or an earlier reference solution), so their own code is never overwritten.
    // Differing ones are reported instead.
    public static (List<string> Added, List<string> Differing) AddProvidedFiles(Challenge challenge, string root)
    {
        root = WorkspacePaths.ForWrite(root);
        List<string> added = [], differing = [];
        var layers = Layers(challenge, includeOwnSolution: false).Where(Directory.Exists).ToList();
        var fixtures = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var directory in layers)
        {
            foreach (var source in ShippedFiles(directory))
            {
                var relative = Path.GetRelativePath(directory, source);
                var parts = relative.Split(Path.DirectorySeparatorChar);
                if (parts[^1] == FixtureFileName || (parts.Length > 1 && FixtureProjects.Contains(parts[0])))
                {
                    fixtures[relative] = source;
                    continue;
                }
                if (directory != challenge.StarterDirectory)
                {
                    continue;
                }
                var target = WorkspacePaths.ForWrite(root, relative);
                if (!File.Exists(target))
                {
                    Replace(source, root, relative);
                    added.Add(relative);
                }
                else
                {
                    var current = ReadNormalized(target);
                    if (current == ReadNormalized(source))
                    {
                        continue;
                    }
                    if (layers.Where(d => d != challenge.StarterDirectory).Select(d => Path.Combine(d, relative))
                        .Any(f => File.Exists(f) && ReadNormalized(f) == current))
                    {
                        Replace(source, root, relative);
                        added.Add(relative);
                    }
                    else
                    {
                        differing.Add(relative);
                    }
                }
            }
        }
        foreach (var (relative, source) in fixtures)
        {
            Replace(source, root, relative);
        }
        return (added, differing);
    }

    static IEnumerable<string> ShippedFiles(string directory) =>
        Directory.EnumerateFiles(directory).Concat(Directory.EnumerateDirectories(directory)
            .Where(dir => !SkippedDirectories.Contains(Path.GetFileName(dir)))
            .SelectMany(ShippedFiles));

    static string ReadNormalized(string path) => File.ReadAllText(path).ReplaceLineEndings("\n");

    // File.Copy keeps the source's timestamp, which can be older than the build output, and then an incremental
    // build skips the new file. Stamp it so the next build picks it up.
    static void Replace(string source, string root, string relative, bool stamp = true)
    {
        var target = WorkspacePaths.ForWrite(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = WorkspacePaths.ForWrite(root, $"{relative}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(source, temp);
            if (stamp)
            {
                File.SetLastWriteTimeUtc(temp, DateTime.UtcNow);
            }
            File.Move(temp, WorkspacePaths.ForWrite(root, relative), overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public static string BackUp(string root)
    {
        root = WorkspacePaths.ForWrite(root);
        var backupRelative = Path.Combine(LearnerWorkspace.MetadataDirectory, $"backup-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}");
        var backup = Directory.CreateDirectory(WorkspacePaths.ForWrite(root, backupRelative));
        try
        {
            foreach (var entry in new DirectoryInfo(root).EnumerateFileSystemInfos())
            {
                if (entry.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)
                    || entry.Name.Equals(LearnerWorkspace.MetadataDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var destination = WorkspacePaths.ForWrite(root, Path.Combine(backupRelative, entry.Name));
                if (entry is DirectoryInfo directory)
                {
                    directory.MoveTo(destination);
                }
                else
                {
                    ((FileInfo)entry).MoveTo(destination);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Couldn't back up the workspace. Files already moved are in {backup.FullName}.", e);
        }
        return backup.FullName;
    }

    public static string? InitializeGit(string root)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            root = WorkspacePaths.ForWrite(root);
            WorkspacePaths.ForWrite(root, ".git");
            if (RunGit(root, budget.Token, "init", "--quiet").ExitCode != 0)
            {
                return "Couldn't initialize Git. The starter files are ready.";
            }
            Directory.CreateDirectory(WorkspacePaths.ForWrite(root, Path.Combine(".git", "info")));
            var exclude = WorkspacePaths.ForWrite(root, Path.Combine(".git", "info", "exclude"));
            File.AppendAllText(exclude, $"\n/{LearnerWorkspace.MetadataDirectory}/\n");
            if (RunGit(root, budget.Token, "add", "--all").ExitCode != 0)
            {
                return "Couldn't stage the Git starter. The starter files are ready.";
            }

            var commit = new List<string>();
            foreach (var (key, fallback) in new[] { ("user.name", "Aspire Academy"), ("user.email", "academy@learnaspire.dev") })
            {
                var (exit, value) = RunGit(root, budget.Token, "config", "--get", key);
                if (exit is not (0 or 1))
                {
                    return "Couldn't read the Git configuration. The starter files are ready.";
                }
                if (exit == 1 || string.IsNullOrWhiteSpace(value))
                {
                    commit.AddRange(["-c", $"{key}={fallback}"]);
                }
            }
            commit.AddRange(["commit", "--quiet", "-m", "Add Aspire Academy starter"]);
            if (RunGit(root, budget.Token, [.. commit]).ExitCode != 0)
            {
                return "Couldn't commit the Git starter. The starter files are ready.";
            }
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            return "Git setup timed out. The starter files are ready.";
        }
        catch (Win32Exception e) when (e.NativeErrorCode is 2 or 3)
        {
            return "Git isn't available. The starter files are ready.";
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return "Couldn't set up Git. The starter files are ready.";
        }
        return null;
    }

    static (int ExitCode, string Output) RunGit(string root, CancellationToken ct, params string[] arguments)
    {
        ct.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES" })
        {
            startInfo.Environment.Remove(name);
        }
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GCM_INTERACTIVE"] = "never";
        startInfo.Environment["GIT_EDITOR"] = "true";
        startInfo.Environment.Remove("GIT_ASKPASS");
        startInfo.Environment.Remove("SSH_ASKPASS");
        string[] config =
        [
            "-c", "core.editor=true",
            "-c", "commit.gpgsign=false",
            "-c", "core.autocrlf=false",
            "-c", "credential.helper=",
            "-c", "core.hooksPath=.aspire-academy/no-hooks",
        ];
        foreach (var argument in config.Concat(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }
        using var git = Process.Start(startInfo)!;
        try
        {
            git.StandardInput.Close();
            var output = git.StandardOutput.ReadToEndAsync(ct);
            var errors = git.StandardError.ReadToEndAsync(ct);
            Task.WhenAll(git.WaitForExitAsync(ct), output, errors).WaitAsync(ct).GetAwaiter().GetResult();
            return (git.ExitCode, output.GetAwaiter().GetResult());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            try
            {
                git.Kill(entireProcessTree: true);
                git.WaitForExit(250);
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException)
            {
                // Git can exit while the timeout is being handled.
            }
            throw;
        }
    }
}
