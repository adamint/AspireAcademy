using AspireAcademy.Api.Auth;
using AspireAcademy.Api.Content;
using AspireAcademy.Api.Data;
using AspireAcademy.Api.Gamification;
using AspireAcademy.Grader.Runner;
using System.Security.Claims;

namespace AspireAcademy.Api.Endpoints;

public static class ProgressEndpoints
{
    // The grader adds these before the challenge's own checks.
    static readonly string[] GraderChecks = ["apphost", "builds"];

    public static void MapProgressEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/curriculum", (ContentIndex content) => content.Catalog.Tracks.Select(t => new
        {
            t.Id,
            t.Order,
            t.Title,
            t.Summary,
            Lessons = t.Lessons.Select(l => new { Key = ContentIndex.LessonKey(t, l), l.Id, l.Title, l.Order, l.Xp, l.Challenge }),
            Challenges = t.Challenges.Select(c => new { c.Id, c.Title, c.Order, c.Xp, c.Summary }),
            Quiz = t.Quiz is { } q ? new { q.Id, q.Title, q.Xp, Questions = q.Questions.Count } : null,
        }));

        api.MapGet("/achievements", (ContentIndex content) => content.Achievements);

        api.MapGet("/leaderboard/{period}", async (string period, LeaderboardService leaderboards, CancellationToken ct) =>
            period is LeaderboardService.Weekly or LeaderboardService.AllTime
                ? Results.Ok(await leaderboards.GetAsync(period, ct))
                : Results.NotFound());

        // Anyone can check their answers. Signed-in learners also get XP the first time they pass.
        api.MapPost("/quizzes/{quizId}/check", async (string quizId, QuizSubmission body, ClaimsPrincipal principal, IAcademyStore store, ContentIndex content, TimeProvider time, CancellationToken ct) =>
        {
            if (!content.Quizzes.TryGetValue(quizId, out var quiz))
            {
                return Results.NotFound();
            }
            if (body.Answers is not { } answers || answers.Count != quiz.Questions.Count)
            {
                return Results.BadRequest(new { error = $"Send one answer for each of the {quiz.Questions.Count} questions." });
            }
            var results = quiz.Questions.Select((q, i) => new QuizAnswer(answers[i] == q.Answer, q.Answer, q.Explanation)).ToList();
            var correct = results.Count(r => r.Correct);
            var passed = quiz.IsPassing(correct);
            var unrewarded = Results.Ok(new { Correct = correct, Total = results.Count, Passed = passed, Results = results, Award = (object?)null });
            if (!passed || principal.Identity?.IsAuthenticated != true)
            {
                return unrewarded;
            }
            Award award = null!;
            UserDoc user;
            try
            {
                user = await store.UpdateUserAsync(principal.UserId(), u =>
                {
                    var existing = u ?? throw new UserGoneException();
                    award = Progression.CompleteQuiz(existing, content, quizId, time.GetUtcNow());
                    return existing;
                }, ct);
            }
            catch (UserGoneException)
            {
                return unrewarded;
            }
            return Results.Ok(new
            {
                Correct = correct,
                Total = results.Count,
                Passed = passed,
                Results = results,
                Award = new { award.Xp, award.NewAchievements, award.AlreadyDone, Profile = Profile(user, time) },
            });
        });

        var me = api.MapGroup("/me").RequireAuthorization();

        me.MapGet("/", async (ClaimsPrincipal principal, IAcademyStore store, TimeProvider time, CancellationToken ct) =>
            await store.GetUserAsync(principal.UserId(), ct) is { } user ? Results.Ok(Profile(user, time)) : Results.NotFound());

        me.MapPut("/settings", async (Settings body, ClaimsPrincipal principal, IAcademyStore store, TimeProvider time, LeaderboardService leaderboards, CancellationToken ct) =>
        {
            UserDoc user;
            try
            {
                user = await store.UpdateUserAsync(principal.UserId(), u =>
                {
                    var existing = u ?? throw new UserGoneException();
                    existing.HideFromLeaderboard = body.HideFromLeaderboard;
                    return existing;
                }, ct);
            }
            catch (UserGoneException)
            {
                return Results.NotFound();
            }
            // Hiding takes effect on the public boards right away, not at the next refresh.
            await leaderboards.RefreshAllAsync(ct);
            return Results.Ok(Profile(user, time));
        });

        me.MapDelete("/", async (ClaimsPrincipal principal, IAcademyStore store, LeaderboardService leaderboards, CancellationToken ct) =>
        {
            await store.DeleteUserAsync(principal.UserId(), ct);
            await leaderboards.RefreshAllAsync(ct);
            return Results.NoContent();
        });

        me.MapPost("/lessons/{trackId}/{lessonId}/complete", async (string trackId, string lessonId, ClaimsPrincipal principal, IAcademyStore store, ContentIndex content, TimeProvider time, CancellationToken ct) =>
        {
            var key = $"{trackId}/{lessonId}";
            if (!content.Lessons.ContainsKey(key))
            {
                return Results.NotFound();
            }
            return await ApplyAsync(principal, store, time, (user, now) => Progression.CompleteLesson(user, content, key, now), ct);
        });

        // Grader results from `aspire-academy check`. Trust is best-effort: the stakes are XP, and the server
        // still decides what passing means and how much it's worth.
        me.MapPost("/challenges/{challengeId}/results", async (string challengeId, ChallengeSubmission body, ClaimsPrincipal principal, IAcademyStore store, ContentIndex content, TimeProvider time, CancellationToken ct) =>
        {
            if (!content.Challenges.TryGetValue(challengeId, out var challenge))
            {
                return Results.NotFound();
            }
            if (body.Results is not { Count: > 0 and <= 100 })
            {
                return Results.BadRequest(new { error = "Send the results from aspire-academy check." });
            }
            var passed = Passed(challenge.Checks, body.Results);
            return await ApplyAsync(principal, store, time, (user, now) => Progression.RecordChallengeResult(user, content, challengeId, passed, body.ToolVersion, now), ct);
        });
    }

    public static bool Passed(IEnumerable<CheckSpec> checks, IReadOnlyList<SubmittedCheck> results)
    {
        var passedIds = results.Where(r => r.Passed).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        return results.All(r => r.Passed) && GraderChecks.Concat(checks.Select(c => c.Id)).All(passedIds.Contains);
    }

    static async Task<IResult> ApplyAsync(ClaimsPrincipal principal, IAcademyStore store, TimeProvider time, Func<UserDoc, DateTimeOffset, Award> apply, CancellationToken ct)
    {
        Award award = null!;
        UserDoc user;
        try
        {
            user = await store.UpdateUserAsync(principal.UserId(), u =>
            {
                // A signed-in user whose account was deleted. Don't recreate it.
                var existing = u ?? throw new UserGoneException();
                award = apply(existing, time.GetUtcNow());
                return existing;
            }, ct);
        }
        catch (UserGoneException)
        {
            return Results.NotFound();
        }
        return Results.Ok(new { award.Xp, award.NewAchievements, award.AlreadyDone, Profile = Profile(user, time) });
    }

    static object Profile(UserDoc user, TimeProvider time)
    {
        var level = Progression.LevelFor(user.Xp);
        var week = Progression.WeekStart(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime));
        return new
        {
            user.Login,
            user.Name,
            user.AvatarUrl,
            user.Xp,
            WeeklyXp = user.WeekStart == week ? user.WeeklyXp : 0,
            Level = level,
            LevelXp = Progression.CumulativeXpForLevel(level),
            NextLevelXp = level < Progression.MaxLevel ? Progression.CumulativeXpForLevel(level + 1) : (int?)null,
            Streak = Progression.CurrentStreak(user, time.GetUtcNow()),
            user.LongestStreak,
            user.HideFromLeaderboard,
            Lessons = user.Lessons.Keys.Order(),
            Challenges = user.Challenges.Where(c => c.Value.PassedAt is not null).Select(c => c.Key).Order(),
            Quizzes = user.Quizzes.Keys.Order(),
            user.Achievements,
        };
    }

    sealed class UserGoneException : Exception;

    public sealed record Settings(bool HideFromLeaderboard);
    public sealed record SubmittedCheck(string Id, bool Passed);
    public sealed record ChallengeSubmission(List<SubmittedCheck> Results, string? ToolVersion);
    public sealed record QuizSubmission(List<int>? Answers);
    public sealed record QuizAnswer(bool Correct, int Answer, string Explanation);
}
