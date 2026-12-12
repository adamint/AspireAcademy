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
    public bool HideFromLeaderboard { get; set; }

    public int Xp { get; set; }
    public int WeeklyXp { get; set; }
    public DateOnly WeekStart { get; set; }
    public int Streak { get; set; }
    public int LongestStreak { get; set; }
    public DateOnly? LastActiveDate { get; set; }

    public Dictionary<string, DateTimeOffset> Lessons { get; set; } = [];
    public Dictionary<string, ChallengeProgress> Challenges { get; set; } = [];
    public Dictionary<string, DateTimeOffset> Quizzes { get; set; } = [];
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

public sealed class LeaderboardDoc
{
    public const string Partition = "leaderboards";

    public string Id { get; set; } = "";
    public string Pk { get; set; } = Partition;
    public DateTimeOffset ComputedAt { get; set; }
    public DateOnly? WeekStart { get; set; }
    public List<LeaderboardEntry> Entries { get; set; } = [];
}

public sealed record LeaderboardEntry(int Rank, string Login, string? AvatarUrl, int Xp, int Level);
