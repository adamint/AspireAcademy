using AspireAcademy.Tool.Curriculum;
using System.Text.Json.Serialization;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AspireAcademy.Api.Content;

public sealed class AchievementDefinition
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Type { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Count { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Track { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Challenge { get; set; }
}

// The curriculum as the API sees it: what can be completed and what it's worth.
public sealed class ContentIndex
{
    public required Catalog Catalog { get; init; }
    public required List<AchievementDefinition> Achievements { get; init; }

    public Dictionary<string, (Track Track, Lesson Lesson)> Lessons { get; } = [];
    public Dictionary<string, Challenge> Challenges { get; } = [];

    public static ContentIndex Load(string? root = null)
    {
        var catalog = Catalog.Load(root);
        var yaml = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();
        var achievementsPath = Path.Combine(catalog.Root, "achievements.yaml");
        var achievements = File.Exists(achievementsPath)
            ? yaml.Deserialize<AchievementFile>(File.ReadAllText(achievementsPath)).Achievements
            : [];

        var index = new ContentIndex { Catalog = catalog, Achievements = achievements };
        foreach (var track in catalog.Tracks)
        {
            foreach (var lesson in track.Lessons)
            {
                // Lesson ids are only unique within a track, so the API addresses them as "<track>/<lesson>".
                index.Lessons[LessonKey(track, lesson)] = (track, lesson);
            }
            foreach (var challenge in track.Challenges)
            {
                index.Challenges[challenge.Id] = challenge;
            }
        }
        return index;
    }

    public static string LessonKey(Track track, Lesson lesson) => $"{track.Id}/{lesson.Id}";

    sealed class AchievementFile
    {
        public List<AchievementDefinition> Achievements { get; set; } = [];
    }
}
