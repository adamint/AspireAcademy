using AspireAcademy.Api.Content;
using AspireAcademy.Api.Data;

namespace AspireAcademy.Api.Gamification;

public sealed record Award(int Xp, IReadOnlyList<string> NewAchievements, bool AlreadyDone);

// The server decides all XP from recorded completions. Nothing here trusts a client-sent amount.
public static class Progression
{
    public const int MaxLevel = 30;

    // Level n needs 50 * n more XP than level n - 1, so level 2 is 100 XP, level 10 is 2,700 XP
    // and finishing every track lands somewhere in the high teens.
    public static int CumulativeXpForLevel(int level)
    {
        var total = 0;
        for (var l = 2; l <= level; l++)
        {
            total += 50 * l;
        }
        return total;
    }

    public static int LevelFor(int xp)
    {
        var level = 1;
        while (level < MaxLevel && xp >= CumulativeXpForLevel(level + 1))
        {
            level++;
        }
        return level;
    }

    public static DateOnly WeekStart(DateOnly day) =>
        day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static UserDoc NewUser(string id, DateTimeOffset now) => new()
    {
        Id = id,
        CreatedAt = now,
        WeekStart = WeekStart(DateOnly.FromDateTime(now.UtcDateTime)),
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
        progress.Attempts++;
        progress.LastAttemptAt = now;
        progress.ToolVersion = toolVersion;
        if (!passed || progress.PassedAt is not null)
        {
            return new Award(0, [], AlreadyDone: progress.PassedAt is not null);
        }
        progress.PassedAt = now;
        return Earn(user, content, content.Challenges[challengeId].Xp, now);
    }

    public static Award CompleteQuiz(UserDoc user, ContentIndex content, string quizId, DateTimeOffset now)
    {
        if (user.Quizzes.ContainsKey(quizId))
        {
            return new Award(0, [], AlreadyDone: true);
        }
        user.Quizzes[quizId] = now;
        return Earn(user, content, content.Quizzes[quizId].Xp, now);
    }

    static Award Earn(UserDoc user, ContentIndex content, int xp, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var week = WeekStart(today);
        if (user.WeekStart != week)
        {
            user.WeekStart = week;
            user.WeeklyXp = 0;
        }
        user.Xp += xp;
        user.WeeklyXp += xp;

        if (user.LastActiveDate != today)
        {
            user.Streak = user.LastActiveDate == today.AddDays(-1) ? user.Streak + 1 : 1;
            user.LongestStreak = Math.Max(user.LongestStreak, user.Streak);
            user.LastActiveDate = today;
        }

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
        "quizzes" => user.Quizzes.Count >= a.Count,
        "streak" => user.Streak >= a.Count,
        "xp" => user.Xp >= a.Count,
        "track" => content.Catalog.Tracks.FirstOrDefault(t => t.Id == a.Track) is { Challenges.Count: > 0 } track
            && track.Challenges.All(c => user.Challenges.GetValueOrDefault(c.Id)?.PassedAt is not null),
        _ => false,
    };

    // A streak only counts if it reached today or yesterday.
    public static int CurrentStreak(UserDoc user, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        return user.LastActiveDate is { } last && last >= today.AddDays(-1) ? user.Streak : 0;
    }
}
