using System.Text.Json;
using AspireAcademy.Tool.Curriculum;

namespace AspireAcademy.Tool.Workspace;

// A learner's app folder, marked with .aspire-academy.json so the CLI and MCP server know the current challenge.
public sealed class LearnerWorkspace
{
    public const string MarkerFile = ".aspire-academy.json";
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
                var state = JsonSerializer.Deserialize<MarkerState>(File.ReadAllText(marker), JsonOptions);
                return new LearnerWorkspace { Root = dir.FullName, ChallengeId = state?.Challenge };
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

    static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules", ".git", ".vs" };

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
    public static (List<string> Added, List<string> Differing) AddProvidedFiles(Challenge challenge, string root, bool newTrack)
    {
        List<string> added = [], differing = [];
        var shipped = Layers(challenge, includeOwnSolution: false).Where(d => d != challenge.StarterDirectory).ToList();
        // Moving into another track also brings in what that track's app and earlier challenges provide (a test project,
        // say), but never earlier solutions: the learner's own version of those is already in the workspace.
        IEnumerable<string> sources = newTrack
            ? [challenge.Track.AppDirectory, .. challenge.Track.Challenges.TakeWhile(c => c != challenge).Select(c => c.StarterDirectory), challenge.StarterDirectory]
            : [challenge.StarterDirectory];
        foreach (var directory in sources.Where(Directory.Exists))
        {
            foreach (var source in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(directory, source);
                if (relative.Split(Path.DirectorySeparatorChar).Any(SkippedDirectories.Contains))
                {
                    continue;
                }
                var target = Path.Combine(root, relative);
                if (Path.GetFileName(relative) == FixtureFileName)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Replace(source, target);
                    continue;
                }
                if (!File.Exists(target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Replace(source, target);
                    added.Add(relative);
                }
                else if (directory == challenge.StarterDirectory && File.ReadAllText(target) != File.ReadAllText(source))
                {
                    var current = File.ReadAllText(target);
                    if (shipped.Select(d => Path.Combine(d, relative)).Any(f => File.Exists(f) && File.ReadAllText(f) == current))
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
        return (added, differing);
    }

    // File.Copy keeps the source's timestamp, which can be older than the build output, and then an incremental
    // build skips the new file. Stamp it so the next build picks it up.
    static void Replace(string source, string target)
    {
        File.Copy(source, target, overwrite: true);
        File.SetLastWriteTimeUtc(target, DateTime.UtcNow);
    }

    // Clears a workspace before --reset, keeping git history.
    public static void Clear(string root)
    {
        // A .git file (worktrees, submodules) points at the repository, so it stays too.
        foreach (var file in Directory.GetFiles(root).Where(f => Path.GetFileName(f) != ".git"))
        {
            File.Delete(file);
        }
        foreach (var dir in Directory.GetDirectories(root).Where(d => Path.GetFileName(d) != ".git"))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
