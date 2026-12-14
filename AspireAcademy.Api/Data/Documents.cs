using System.Text.Json.Serialization;

namespace AspireAcademy.Api.Data;

// Everything about a learner lives in one document, so every write is a single item update.
public sealed class UserDoc
{
    public const string Partition = "users";

    public string Id { get; set; } = "";
    public string Pk { get; set; } = Partition;
    public long GitHubId { get; set; }
    public string Login { get; set; } = "";
    public string? Name { get; set; }
    public string? AvatarUrl { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? AccountGeneration { get; set; }

    public int Xp { get; set; }

    public Dictionary<string, DateTimeOffset> Lessons { get; set; } = [];
    public Dictionary<string, ChallengeProgress> Challenges { get; set; } = [];
    public Dictionary<string, DateTimeOffset> Achievements { get; set; } = [];

    [JsonPropertyName("_etag")]
    public string? ETag { get; set; }

    public static string IdFor(long gitHubId) => $"gh-{gitHubId}";
}

public sealed class ChallengeProgress
{
    public int Attempts { get; set; }
    public DateTimeOffset LastAttemptAt { get; set; }
    public DateTimeOffset? PassedAt { get; set; }
    public string? ToolVersion { get; set; }
}
