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
    static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules", ".git", ".vs" };

    // Each challenge's solution/ folder holds only what it changes, so the starter for challenge N is the
    // track's app plus solutions 1..N-1, and the solution is that plus its own overlay.
    public static void Starter(Challenge challenge, string destination) =>
        Copy(destination, [.. Layers(challenge, includeOwnSolution: false), challenge.StarterDirectory]);

    public static void Solution(Challenge challenge, string destination) =>
        Copy(destination, [.. Layers(challenge, includeOwnSolution: true)]);

    public static void Wrong(Challenge challenge, string wrongDirectory, string destination) =>
        Copy(destination, [.. Layers(challenge, includeOwnSolution: true), wrongDirectory]);

    static IEnumerable<string> Layers(Challenge challenge, bool includeOwnSolution)
    {
        yield return challenge.Track.AppDirectory;
        foreach (var earlier in challenge.Track.Challenges.TakeWhile(c => c != challenge))
        {
            yield return earlier.SolutionDirectory;
        }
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

    // Clears a workspace before --reset, keeping git history.
    public static void Clear(string root)
    {
        foreach (var file in Directory.GetFiles(root))
        {
            File.Delete(file);
        }
        foreach (var dir in Directory.GetDirectories(root).Where(d => Path.GetFileName(d) != ".git"))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
