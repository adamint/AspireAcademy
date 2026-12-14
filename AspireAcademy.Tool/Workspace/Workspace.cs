using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using AspireAcademy.Tool.Curriculum;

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
        File.WriteAllText(Path.Combine(Root, MarkerFile), JsonSerializer.Serialize(new MarkerState { Challenge = ChallengeId }, JsonOptions));

    sealed class MarkerState
    {
        public string? Challenge { get; set; }
    }

    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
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
        Directory.CreateDirectory(destination);
        foreach (var layer in layers.Where(Directory.Exists))
        {
            CopyDirectory(layer, destination);
        }
    }

    static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var dir in Directory.GetDirectories(source))
        {
            var name = Path.GetFileName(dir);
            if (!SkippedDirectories.Contains(name))
            {
                CopyDirectory(dir, Path.Combine(destination, name));
            }
        }
    }

    // When an existing workspace switches to a challenge that ships provided files (its starter/ folder), copy in the
    // ones that are missing. A file the learner has is replaced only when it's still exactly a version we shipped
    // (the track's app, an earlier starter, or an earlier reference solution), so their own code is never overwritten.
    // Differing ones are reported instead.
    public static (List<string> Added, List<string> Differing) AddProvidedFiles(Challenge challenge, string root)
    {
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
                var target = Path.Combine(root, relative);
                if (!File.Exists(target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Replace(source, target);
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
                        Replace(source, target);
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
            var target = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Replace(source, target);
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
    static void Replace(string source, string target)
    {
        File.Copy(source, target, overwrite: true);
        File.SetLastWriteTimeUtc(target, DateTime.UtcNow);
    }

    public static string BackUp(string root)
    {
        var metadata = new DirectoryInfo(Path.Combine(root, LearnerWorkspace.MetadataDirectory));
        if (metadata.LinkTarget is not null)
        {
            throw new IOException($"Can't back up the workspace: {metadata.FullName} is a symbolic link.");
        }
        var backup = metadata.CreateSubdirectory($"backup-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}");
        try
        {
            foreach (var entry in new DirectoryInfo(root).EnumerateFileSystemInfos())
            {
                if (entry.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)
                    || entry.Name.Equals(LearnerWorkspace.MetadataDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var destination = Path.Combine(backup.FullName, entry.Name);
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
        try
        {
            if (!RunGit(root, "init", "--quiet"))
            {
                return "Couldn't initialize Git. The starter files are ready.";
            }
            var info = Directory.CreateDirectory(Path.Combine(root, ".git", "info"));
            File.AppendAllText(Path.Combine(info.FullName, "exclude"), $"\n/{LearnerWorkspace.MetadataDirectory}/\n");
            if (!RunGit(root, "add", "--all")
                || !RunGit(root, "-c", "user.name=Aspire Academy", "-c", "user.email=academy@learnaspire.dev",
                    "-c", "commit.gpgSign=false", "-c", "core.hooksPath=.aspire-academy/no-hooks",
                    "commit", "--quiet", "-m", "Add Aspire Academy starter"))
            {
                return "Couldn't commit the starter. The files are ready.";
            }
        }
        catch (Win32Exception)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "Couldn't set up Git. The starter files are ready.";
        }
        return null;
    }

    static bool RunGit(string root, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES" })
        {
            startInfo.Environment.Remove(name);
        }
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        using var git = Process.Start(startInfo)!;
        var output = git.StandardOutput.ReadToEndAsync();
        var errors = git.StandardError.ReadToEndAsync();
        git.WaitForExit();
        Task.WaitAll(output, errors);
        return git.ExitCode == 0;
    }
}
