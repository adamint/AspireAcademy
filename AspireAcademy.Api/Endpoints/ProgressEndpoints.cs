using AspireAcademy.Api.Content;
using AspireAcademy.Api.Data;
using AspireAcademy.Api.Gamification;
using AspireAcademy.Grader.Runner;

namespace AspireAcademy.Api.Endpoints;

public static class ProgressEndpoints
{
    const int MaxIdLength = 128;
    const int MaxToolVersionLength = 128;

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
            Challenges = t.Challenges.Select(c => new { c.Id, c.Title, c.Order, c.Xp, c.Summary, c.Principles }),
        }));

        api.MapGet("/achievements", (ContentIndex content) => content.Achievements);

        var me = api.MapGroup("/me").RequireAuthorization();

        me.MapGet("/", (HttpContext context, ContentIndex content) => Results.Ok(Profile(User(context), content)));

        me.MapDelete("/", async (HttpContext context, IAcademyStore store, CancellationToken ct) =>
            await store.DeleteUserAsync(User(context), ct) ? Results.NoContent() : Results.Unauthorized());

        me.MapPost("/lessons/{trackId}/{lessonId}/complete", async (string trackId, string lessonId, HttpContext context, IAcademyStore store, ContentIndex content, TimeProvider time, CancellationToken ct) =>
        {
            if (trackId.Length > MaxIdLength || lessonId.Length > MaxIdLength)
            {
                return Results.BadRequest(new { error = "Track and lesson ids must be at most 128 characters." });
            }
            var key = $"{trackId}/{lessonId}";
            if (!content.Lessons.ContainsKey(key))
            {
                return Results.NotFound();
            }
            return await ApplyAsync(User(context), store, content, time, (user, now) => Progression.CompleteLesson(user, content, key, now), ct);
        });

        // The server decides what passing means and how much it's worth.
        me.MapPost("/challenges/{challengeId}/results", async (string challengeId, ChallengeSubmission body, HttpContext context, IAcademyStore store, ContentIndex content, TimeProvider time, CancellationToken ct) =>
        {
            if (challengeId.Length > MaxIdLength)
            {
                return Results.BadRequest(new { error = "Challenge ids must be at most 128 characters." });
            }
            if (!content.Challenges.TryGetValue(challengeId, out var challenge))
            {
                return Results.NotFound();
            }
            if (body.Results is not { Count: > 0 and <= 100 } ||
                body.Results.Any(r => r?.Id is not { Length: > 0 and <= MaxIdLength }))
            {
                return Results.BadRequest(new { error = "Send 1 to 100 check results with ids of at most 128 characters." });
            }
            if (body.ToolVersion is { Length: > MaxToolVersionLength })
            {
                return Results.BadRequest(new { error = "Tool version must be at most 128 characters." });
            }
            // Older clients omit the revision. The current tool supplies the linked catalog's YAML hash.
            if (body.CatalogRevision is not null &&
                !string.Equals(body.CatalogRevision, challenge.CatalogRevision, StringComparison.Ordinal))
            {
                return Results.Conflict(new { error = "Challenge changed. Recheck with the current tool." });
            }
            var passed = Passed(challenge.Checks, body.Results);
            return await ApplyAsync(User(context), store, content, time, (user, now) => Progression.RecordChallengeResult(user, content, challengeId, passed, body.ToolVersion, now), ct);
        });
    }

    public static bool Passed(IEnumerable<CheckSpec> checks, IReadOnlyList<SubmittedCheck> results)
    {
        var passedIds = results.Where(r => r.Passed).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        return results.All(r => r.Passed) && GraderChecks.Concat(checks.Select(c => c.Id)).All(passedIds.Contains);
    }

    static async Task<IResult> ApplyAsync(UserDoc snapshot, IAcademyStore store, ContentIndex content, TimeProvider time, Func<UserDoc, DateTimeOffset, Award> apply, CancellationToken ct)
    {
        Award award = null!;
        UserDoc user;
        try
        {
            user = await store.UpdateUserAsync(snapshot.Id, existing =>
            {
                // A concurrent delete can change the account generation between authentication and a retry.
                if (existing is null || existing.AccountGeneration != snapshot.AccountGeneration)
                {
                    throw new AccountChangedException();
                }
                award = apply(existing, time.GetUtcNow());
                return award.AlreadyDone ? null : existing;
            }, ct, snapshot);
        }
        catch (AccountChangedException)
        {
            return Results.Unauthorized();
        }
        return Results.Ok(new { award.Xp, award.NewAchievements, award.AlreadyDone, Profile = Profile(user, content) });
    }

    static UserDoc User(HttpContext context) => context.Features.Get<UserDoc>()!;

    static object Profile(UserDoc user, ContentIndex content) => new
    {
        user.Login,
        user.Name,
        user.AvatarUrl,
        user.Xp,
        Lessons = user.Lessons.Keys.Order(),
        Challenges = user.Challenges.Where(c => c.Value.PassedAt is not null).Select(c => c.Key).Order(),
        Achievements = content.Achievements.Where(a => user.Achievements.ContainsKey(a.Id))
            .ToDictionary(a => a.Id, a => user.Achievements[a.Id]),
    };

    sealed class AccountChangedException : Exception;

    public sealed record SubmittedCheck(string Id, bool Passed);
    public sealed record ChallengeSubmission(List<SubmittedCheck> Results, string? ToolVersion, string? CatalogRevision = null);
}
