using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AspireAcademy.Api.Auth;
using AspireAcademy.Api.Content;
using AspireAcademy.Api.Data;
using AspireAcademy.Api.Endpoints;
using AspireAcademy.Api.Gamification;
using Microsoft.Extensions.DependencyInjection;

namespace AspireAcademy.Api.Tests;

public class ProgressionTests
{
    static readonly ContentIndex Content = ContentIndex.Load(Path.Combine(AppContext.BaseDirectory, "curriculum"));
    static readonly DateTimeOffset Wednesday = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(99, 1)]
    [InlineData(100, 2)]
    [InlineData(249, 2)]
    [InlineData(250, 3)]
    [InlineData(1_000_000, Progression.MaxLevel)]
    public void LevelCurve(int xp, int level) => Assert.Equal(level, Progression.LevelFor(xp));

    [Fact]
    public void WeekStartsOnMonday()
    {
        Assert.Equal(new DateOnly(2026, 12, 7), Progression.WeekStart(new DateOnly(2026, 12, 9)));
        Assert.Equal(new DateOnly(2026, 12, 7), Progression.WeekStart(new DateOnly(2026, 12, 13)));
        Assert.Equal(new DateOnly(2026, 12, 14), Progression.WeekStart(new DateOnly(2026, 12, 14)));
    }

    [Fact]
    public void LessonXpOnlyOnce()
    {
        var user = Progression.NewUser("u", Wednesday);
        var key = Content.Lessons.Keys.First();

        Assert.Equal(20, Progression.CompleteLesson(user, Content, key, Wednesday).Xp);
        var again = Progression.CompleteLesson(user, Content, key, Wednesday);
        Assert.Equal(0, again.Xp);
        Assert.True(again.AlreadyDone);
        Assert.Equal(20, user.Xp);
        Assert.Contains("first-lesson", user.Achievements.Keys);
    }

    [Fact]
    public void StreaksCountConsecutiveDaysAndResetAfterAGap()
    {
        var user = Progression.NewUser("u", Wednesday);
        var lessons = Content.Lessons.Keys.ToList();

        Progression.CompleteLesson(user, Content, lessons[0], Wednesday);
        Progression.CompleteLesson(user, Content, lessons[1], Wednesday.AddHours(2));
        Assert.Equal(1, user.Streak);
        Progression.CompleteLesson(user, Content, lessons[2], Wednesday.AddDays(1));
        Progression.CompleteLesson(user, Content, lessons[3], Wednesday.AddDays(2));
        Assert.Equal(3, user.Streak);
        Assert.Contains("streak-3", user.Achievements.Keys);

        Assert.Equal(3, Progression.CurrentStreak(user, Wednesday.AddDays(3)));
        Assert.Equal(0, Progression.CurrentStreak(user, Wednesday.AddDays(4)));
        Progression.CompleteLesson(user, Content, lessons[4], Wednesday.AddDays(5));
        Assert.Equal(1, user.Streak);
        Assert.Equal(3, user.LongestStreak);
    }

    [Fact]
    public void WeeklyXpResetsOnANewWeek()
    {
        var user = Progression.NewUser("u", Wednesday);
        var challenges = Content.Challenges.Keys.ToList();
        Progression.RecordChallengeResult(user, Content, challenges[0], passed: true, "0.1.0", Wednesday);
        Assert.Equal(user.Xp, user.WeeklyXp);

        Progression.RecordChallengeResult(user, Content, challenges[1], passed: true, "0.1.0", Wednesday.AddDays(6));
        Assert.Equal(Content.Challenges[challenges[1]].Xp, user.WeeklyXp);
        Assert.Equal(Content.Challenges[challenges[0]].Xp + Content.Challenges[challenges[1]].Xp, user.Xp);
    }

    [Fact]
    public void FailedAttemptsAreRecordedWithoutXp()
    {
        var user = Progression.NewUser("u", Wednesday);
        var id = Content.Challenges.Keys.First();
        Assert.Equal(0, Progression.RecordChallengeResult(user, Content, id, passed: false, null, Wednesday).Xp);
        Assert.True(Progression.RecordChallengeResult(user, Content, id, passed: true, null, Wednesday).Xp > 0);
        Assert.Equal(0, Progression.RecordChallengeResult(user, Content, id, passed: true, null, Wednesday).Xp);
        Assert.Equal(3, user.Challenges[id].Attempts);
    }

    [Fact]
    public void FinishingATrackEarnsItsAchievement()
    {
        var user = Progression.NewUser("u", Wednesday);
        foreach (var challenge in Content.Catalog.Tracks.Single(t => t.Id == "basics").Challenges)
        {
            Progression.RecordChallengeResult(user, Content, challenge.Id, passed: true, null, Wednesday);
        }
        Assert.Contains("track-basics", user.Achievements.Keys);
    }

    [Fact]
    public void SubmissionsMustPassEveryCheck()
    {
        var checks = Content.Challenges["basics-add-apphost"].Checks;
        var all = new[] { "apphost", "builds" }.Concat(checks.Select(c => c.Id)).Select(id => new ProgressEndpoints.SubmittedCheck(id, true)).ToList();

        Assert.True(ProgressEndpoints.Passed(checks, all));
        Assert.False(ProgressEndpoints.Passed(checks, all.Skip(1).ToList()));
        Assert.False(ProgressEndpoints.Passed(checks, [.. all, new("extra", false)]));
    }
}

public class EndpointTests : IClassFixture<TestHost>
{
    readonly TestHost host;

    public EndpointTests(TestHost host) => this.host = host;

    static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task MeRequiresSignIn() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().GetAsync("/api/me")).StatusCode);

    [Fact]
    public async Task CurriculumListsTracks()
    {
        var tracks = await Json(await host.CreateClient().GetAsync("/api/curriculum"));
        var basics = tracks.EnumerateArray().Single(t => t.GetProperty("id").GetString() == "basics");
        Assert.Equal(4, basics.GetProperty("challenges").GetArrayLength());
        Assert.Contains(basics.GetProperty("lessons").EnumerateArray(), l => l.GetProperty("key").GetString() == "basics/02-add-an-apphost");
    }

    [Fact]
    public async Task QuizzesAreCheckedForAnyoneAndAwardXpOnceWhenSignedIn()
    {
        int[] right = [1, 2, 0, 2, 1];
        object Answers(params int[] a) => new { answers = a };

        var anonymous = await Json(await host.CreateClient().PostAsJsonAsync("/api/quizzes/basics-quiz/check", Answers(right)));
        Assert.True(anonymous.GetProperty("passed").GetBoolean());
        Assert.Equal(JsonValueKind.Null, anonymous.GetProperty("award").ValueKind);

        var client = await host.SignedInAsync("quiz-taker");
        var failing = await Json(await client.PostAsJsonAsync("/api/quizzes/basics-quiz/check", Answers(1, 2, 0, 0, 0)));
        Assert.False(failing.GetProperty("passed").GetBoolean());
        Assert.False(failing.GetProperty("results")[3].GetProperty("correct").GetBoolean());
        Assert.Equal(2, failing.GetProperty("results")[3].GetProperty("answer").GetInt32());

        // 4 of 5 is enough to pass.
        var passing = await Json(await client.PostAsJsonAsync("/api/quizzes/basics-quiz/check", Answers(1, 2, 0, 2, 0)));
        Assert.Equal(50, passing.GetProperty("award").GetProperty("xp").GetInt32());
        var again = await Json(await client.PostAsJsonAsync("/api/quizzes/basics-quiz/check", Answers(right)));
        Assert.True(again.GetProperty("award").GetProperty("alreadyDone").GetBoolean());

        var me = await Json(await client.GetAsync("/api/me"));
        Assert.Equal(50, me.GetProperty("xp").GetInt32());
        Assert.Equal("basics-quiz", me.GetProperty("quizzes")[0].GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/quizzes/basics-quiz/check", Answers(1))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/quizzes/nope/check", Answers(1))).StatusCode);
    }

    [Fact]
    public async Task LessonCompletionAwardsXpOnce()
    {
        var client = await host.SignedInAsync("lesson-learner");
        var first = await Json(await client.PostAsync("/api/me/lessons/basics/01-meet-bazaar/complete", null));
        Assert.Equal(20, first.GetProperty("xp").GetInt32());
        Assert.Contains("first-lesson", first.GetProperty("newAchievements").EnumerateArray().Select(a => a.GetString()));

        var again = await Json(await client.PostAsync("/api/me/lessons/basics/01-meet-bazaar/complete", null));
        Assert.Equal(0, again.GetProperty("xp").GetInt32());
        Assert.Equal(20, again.GetProperty("profile").GetProperty("xp").GetInt32());

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/me/lessons/basics/nope/complete", null)).StatusCode);
    }

    [Fact]
    public async Task ChallengeResultsAwardXpOnlyWhenEveryCheckPassed()
    {
        var client = await host.SignedInAsync("grader-user");
        var ids = new[] { "apphost", "builds" }.Concat(ContentIndex.Load().Challenges["basics-add-apphost"].Checks.Select(c => c.Id)).ToList();
        var partial = await Json(await client.PostAsJsonAsync("/api/me/challenges/basics-add-apphost/results",
            new { results = ids.SkipLast(1).Select(id => new { id, passed = true }), toolVersion = "0.1.0" }));
        Assert.Equal(0, partial.GetProperty("xp").GetInt32());

        var full = await Json(await client.PostAsJsonAsync("/api/me/challenges/basics-add-apphost/results",
            new { results = ids.Select(id => new { id, passed = true }), toolVersion = "0.1.0" }));
        Assert.Equal(100, full.GetProperty("xp").GetInt32());
        Assert.Contains("basics-add-apphost", full.GetProperty("profile").GetProperty("challenges").EnumerateArray().Select(c => c.GetString()));

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/me/challenges/nope/results", new { results = new[] { new { id = "x", passed = true } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/me/challenges/basics-add-apphost/results", new { results = Array.Empty<object>() })).StatusCode);
    }

    [Fact]
    public async Task LeaderboardRanksByXpAndRespectsHiding()
    {
        var top = await host.SignedInAsync("board-top");
        var hidden = await host.SignedInAsync("board-hidden");
        foreach (var lesson in new[] { "01-meet-bazaar", "02-add-an-apphost", "03-service-defaults" })
        {
            await top.PostAsync($"/api/me/lessons/basics/{lesson}/complete", null);
            await hidden.PostAsync($"/api/me/lessons/basics/{lesson}/complete", null);
        }
        await Json(await hidden.PutAsJsonAsync("/api/me/settings", new { hideFromLeaderboard = true }));

        // Boards are cached; jump past the refresh window.
        host.Time.Advance(LeaderboardService.MaxAge + TimeSpan.FromMinutes(1));
        var board = await Json(await host.CreateClient().GetAsync("/api/leaderboard/all-time"));
        var logins = board.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("login").GetString()).ToList();
        Assert.Contains("board-top", logins);
        Assert.DoesNotContain("board-hidden", logins);

        Assert.Equal(HttpStatusCode.OK, (await host.CreateClient().GetAsync("/api/leaderboard/weekly")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.CreateClient().GetAsync("/api/leaderboard/monthly")).StatusCode);
    }

    [Fact]
    public async Task DeletingTheAccountRemovesIt()
    {
        var client = await host.SignedInAsync("leaving");
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task WebSignInRoundTripsThroughGitHub()
    {
        var client = host.NoRedirects();
        var start = await client.GetAsync("/auth/github/start?returnTo=" + Uri.EscapeDataString("https://learnaspire.dev/progress/"));
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var authorize = start.Headers.Location!;
        Assert.StartsWith("https://github.com/login/oauth/authorize", authorize.ToString());
        var state = System.Web.HttpUtility.ParseQueryString(authorize.Query)["state"];

        var callback = await client.GetAsync($"/auth/github/callback?code=good&state={Uri.EscapeDataString(state!)}");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var landing = callback.Headers.Location!.ToString();
        Assert.StartsWith("https://learnaspire.dev/progress/#token=", landing);

        Assert.NotNull(await host.Store.GetUserAsync(UserDoc.IdFor(42)));
    }

    [Fact]
    public async Task WebSignInRejectsForeignReturnUrlsAndTamperedState()
    {
        var client = host.NoRedirects();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/auth/github/start?returnTo=" + Uri.EscapeDataString("https://evil.example/"))).StatusCode);

        var state = host.Services.GetRequiredService<TokenService>().CreateState("https://learnaspire.dev/");
        var tampered = state[..^2] + (state[^1] == 'A' ? "BB" : "AA");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/auth/github/callback?code=good&state={tampered}")).StatusCode);
    }

    [Fact]
    public async Task DeviceFlowPollsUntilApproved()
    {
        var client = host.CreateClient();
        var start = await Json(await client.PostAsync("/auth/device/start", null));
        Assert.Equal("ABCD-1234", start.GetProperty("userCode").GetString());

        host.GitHub.DevicePollError = "authorization_pending";
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/auth/device/poll", new { code = "dev-123" })).StatusCode);

        host.GitHub.DevicePollError = "access_denied";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/auth/device/poll", new { code = "dev-123" })).StatusCode);

        host.GitHub.DevicePollError = "";
        var done = await Json(await client.PostAsJsonAsync("/auth/device/poll", new { code = "dev-123" }));
        Assert.Equal("octocat", done.GetProperty("login").GetString());
        Assert.False(string.IsNullOrEmpty(done.GetProperty("token").GetString()));
    }

    [Fact]
    public async Task CorsAllowsOnlyTheSite()
    {
        async Task<bool> Allowed(string origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Options, "/api/me");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "GET");
            var response = await host.CreateClient().SendAsync(request);
            return response.Headers.Contains("Access-Control-Allow-Origin");
        }
        Assert.True(await Allowed("https://learnaspire.dev"));
        Assert.False(await Allowed("https://evil.example"));
    }
}
