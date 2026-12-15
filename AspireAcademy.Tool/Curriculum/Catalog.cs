using System.Security.Cryptography;
using System.Text;
using AspireAcademy.Grader.Runner;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AspireAcademy.Tool.Curriculum;

public sealed class Track
{
    public string Id { get; set; } = "";
    public int Order { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Folder { get; set; } = "";

    [YamlIgnore] public string Directory { get; set; } = "";
    [YamlIgnore] public List<Lesson> Lessons { get; set; } = [];
    [YamlIgnore] public List<Challenge> Challenges { get; set; } = [];
    [YamlIgnore] public string AppDirectory => Path.Combine(Directory, "app");
}

public sealed class Lesson
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public int Order { get; set; }
    public int Xp { get; set; } = 20;
    public string? Challenge { get; set; }
    [YamlIgnore] public string Body { get; set; } = "";
}

public sealed class Principle
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
}

public sealed class DocLink
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

public sealed class Challenge
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public int Order { get; set; }
    public int Xp { get; set; }
    public string Summary { get; set; } = "";
    public string? Lesson { get; set; }
    public string Task { get; set; } = "";
    public List<string> Hints { get; set; } = [];
    public List<DocLink> Docs { get; set; } = [];
    // Distributed-systems principles this challenge makes you use, by id from curriculum/principles.yaml.
    public List<string> Principles { get; set; } = [];
    public Dictionary<string, string> Parameters { get; set; } = [];
    public string Mode { get; set; } = CheckModes.Run;
    public List<CheckSpec> Checks { get; set; } = [];
    // Maintainers: wrong solution folder name -> check ids it must fail. Proves it fails for the reason it was written for.
    public Dictionary<string, List<string>> WrongFails { get; set; } = [];

    [YamlIgnore] public Track Track { get; set; } = null!;
    [YamlIgnore] public string CatalogRevision { get; set; } = "";
    [YamlIgnore] public string Directory { get; set; } = "";
    [YamlIgnore] public string StarterDirectory => Path.Combine(Directory, "starter");
    [YamlIgnore] public string SolutionDirectory => Path.Combine(Directory, "solution");
    [YamlIgnore] public string MutantsDirectory => Path.Combine(Directory, "mutants");
    [YamlIgnore] public string[] WrongDirectories =>
        System.IO.Directory.Exists(Path.Combine(Directory, "wrong"))
            ? System.IO.Directory.GetDirectories(Path.Combine(Directory, "wrong")).Order(StringComparer.Ordinal).ToArray()
            : [];
}

public sealed class Catalog
{
    public const string SiteUrl = "https://learnaspire.dev";

    public required string Root { get; init; }
    public required List<Track> Tracks { get; init; }
    public IReadOnlyDictionary<string, Principle> Principles { get; init; } = new Dictionary<string, Principle>();

    public IEnumerable<Challenge> Challenges => Tracks.SelectMany(t => t.Challenges);

    public Challenge? FindChallenge(string id) =>
        Challenges.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    public Lesson? FindLesson(Challenge challenge) =>
        challenge.Track.Lessons.FirstOrDefault(l => l.Id == challenge.Lesson);

    public Challenge? Next(Challenge challenge)
    {
        var all = Challenges.ToList();
        var index = all.IndexOf(challenge);
        return index >= 0 && index + 1 < all.Count ? all[index + 1] : null;
    }

    public static string LessonUrl(Track track, Lesson lesson) => $"{SiteUrl}/tracks/{track.Id}/{lesson.Id}/";

    // Learner workspaces pass .academy/curriculum explicitly. A developer build finds the repo's curriculum folder.
    public static string DefaultRoot =>
        Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_CURRICULUM") is { Length: > 0 } overridden
            ? overridden
            : new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }
                .SelectMany(start => Ancestors(new DirectoryInfo(start)))
                .Select(dir => Path.Combine(dir.FullName, "curriculum"))
                .FirstOrDefault(dir => File.Exists(Path.Combine(dir, "tracks.yaml")))
                ?? throw new InvalidDataException("Couldn't find the curriculum. Set ASPIRE_ACADEMY_CURRICULUM to its folder.");

    static IEnumerable<DirectoryInfo> Ancestors(DirectoryInfo? dir)
    {
        for (; dir is not null; dir = dir.Parent)
        {
            yield return dir;
        }
    }

    static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    public static Catalog Load(string? root = null)
    {
        root ??= DefaultRoot;
        var indexPath = Path.Combine(root, "tracks.yaml");
        var index = Yaml.Deserialize<TrackIndex>(File.ReadAllText(indexPath))
            ?? throw new InvalidDataException($"Missing curriculum tracks in {indexPath}.");
        foreach (var track in index.Tracks)
        {
            track.Directory = Path.Combine(root, "tracks", track.Folder);
            track.Lessons = LoadLessons(Path.Combine(track.Directory, "lessons"));
            track.Challenges = LoadChallenges(track);
        }
        var principlesPath = Path.Combine(root, "principles.yaml");
        var principles = File.Exists(principlesPath)
            ? Yaml.Deserialize<PrincipleIndex>(File.ReadAllText(principlesPath))?.Principles ?? []
            : [];
        return new Catalog
        {
            Root = root,
            Tracks = [.. index.Tracks.OrderBy(t => t.Order)],
            Principles = principles.ToDictionary(p => p.Id, StringComparer.Ordinal),
        };
    }

    static List<Lesson> LoadLessons(string directory)
    {
        if (!System.IO.Directory.Exists(directory))
        {
            return [];
        }
        return System.IO.Directory.GetFiles(directory, "*.md")
            .Select(path =>
            {
                var (frontmatter, body) = SplitFrontmatter(File.ReadAllText(path));
                var lesson = Yaml.Deserialize<Lesson>(frontmatter) ?? new Lesson();
                lesson.Id = Path.GetFileNameWithoutExtension(path);
                lesson.Body = body.Trim();
                return lesson;
            })
            .OrderBy(l => l.Order)
            .ToList();
    }

    static List<Challenge> LoadChallenges(Track track)
    {
        var directory = Path.Combine(track.Directory, "challenges");
        if (!System.IO.Directory.Exists(directory))
        {
            return [];
        }
        return System.IO.Directory.GetDirectories(directory)
            .Select(dir =>
            {
                var yaml = File.ReadAllText(Path.Combine(dir, "challenge.yaml")).ReplaceLineEndings("\n");
                var challenge = Yaml.Deserialize<Challenge>(yaml)
                    ?? throw new InvalidDataException($"Missing challenge in {dir}.");
                // Ids become folder names (verify, check projects), so keep them to plain slugs.
                if (!System.Text.RegularExpressions.Regex.IsMatch(challenge.Id ?? "", "^[a-z0-9][a-z0-9-]*$"))
                {
                    throw new InvalidDataException($"Challenge id '{challenge.Id}' in {dir} must be lowercase letters, digits and dashes.");
                }
                challenge.Track = track;
                challenge.Directory = dir;
                challenge.CatalogRevision = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(yaml)));
                return challenge;
            })
            .OrderBy(c => c.Order)
            .ToList();
    }

    public static (string Frontmatter, string Body) SplitFrontmatter(string text)
    {
        text = text.Replace("\r\n", "\n");
        if (!text.StartsWith("---\n", StringComparison.Ordinal))
        {
            return ("", text);
        }
        var end = text.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        return end < 0 ? ("", text) : (text[4..end], text[(end + 5)..]);
    }

    sealed class TrackIndex
    {
        public List<Track> Tracks { get; set; } = [];
    }

    sealed class PrincipleIndex
    {
        public List<Principle> Principles { get; set; } = [];
    }
}
