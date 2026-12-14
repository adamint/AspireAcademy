using AspireAcademy.Api.Content;
using AspireAcademy.Api.Data;

namespace AspireAcademy.Api.Gamification;

public sealed record Award(int Xp, IReadOnlyList<string> NewAchievements, bool AlreadyDone);

// The server decides all XP from recorded completions. Nothing here trusts a client-sent amount.
public static class Progression
{
    public static UserDoc NewUser(string id, DateTimeOffset now) => new()
    {
        Id = id,
        CreatedAt = now,
        AccountGeneration = Guid.NewGuid(),
    };

    public static Award CompleteLesson(UserDoc user, ContentIndex content, string lessonKey, DateTimeOffset now)
    {
        if (user.Lessons.ContainsKey(lessonKey))
        {
            return new Award(0, [], AlreadyDone: true);
        }
        user.Lessons[lessonKey] = now;
        return Earn(user, content, content.Lessons[lessonKey].Lesson.Xp, now);
    }

    public static Award RecordChallengeResult(UserDoc user, ContentIndex content, string challengeId, bool passed, string? toolVersion, DateTimeOffset now)
    {
        var progress = user.Challenges.TryGetValue(challengeId, out var existing) ? existing : user.Challenges[challengeId] = new ChallengeProgress();
        // Keep attempts leading up to the first pass, not replays of a completed challenge.
        if (progress.PassedAt is not null)
        {
            return new Award(0, [], AlreadyDone: true);
        }
        progress.Attempts++;
        progress.LastAttemptAt = now;
        progress.ToolVersion = toolVersion;
        if (!passed)
        {
            return new Award(0, [], AlreadyDone: false);
        }
        progress.PassedAt = now;
        return Earn(user, content, content.Challenges[challengeId].Xp, now);
    }

    static Award Earn(UserDoc user, ContentIndex content, int xp, DateTimeOffset now)
    {
        user.Xp += xp;

        var earned = new List<string>();
        foreach (var achievement in content.Achievements.Where(a => !user.Achievements.ContainsKey(a.Id)))
        {
            if (IsEarned(achievement, user, content))
            {
                user.Achievements[achievement.Id] = now;
                earned.Add(achievement.Id);
            }
        }
        return new Award(xp, earned, AlreadyDone: false);
    }

    static bool IsEarned(AchievementDefinition a, UserDoc user, ContentIndex content) => a.Type switch
    {
        "lessons" => user.Lessons.Count >= a.Count,
        "challenges" => user.Challenges.Values.Count(c => c.PassedAt is not null) >= a.Count,
        "challenge" => a.Challenge is { } id && user.Challenges.GetValueOrDefault(id)?.PassedAt is not null,
        "track" => content.Catalog.Tracks.FirstOrDefault(t => t.Id == a.Track) is { Challenges.Count: > 0 } track
            && track.Challenges.All(c => user.Challenges.GetValueOrDefault(c.Id)?.PassedAt is not null),
        _ => false,
    };
}
