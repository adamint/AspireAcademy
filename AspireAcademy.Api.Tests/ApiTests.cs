using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AspireAcademy.Api.Auth;
using AspireAcademy.Api.Content;
using AspireAcademy.Api.Data;
using AspireAcademy.Api.Endpoints;
using AspireAcademy.Api.Gamification;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace AspireAcademy.Api.Tests;

public class ProgressionTests
{
    static readonly Lazy<ContentIndex> Catalog = new(() => ContentIndex.Load(Path.Combine(AppContext.BaseDirectory, "curriculum")));
    static ContentIndex Content => Catalog.Value;
    static readonly DateTimeOffset Wednesday = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);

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
    public void LegacyUserDocumentStillDeserializes()
    {
        var user = JsonSerializer.Deserialize<UserDoc>("""
            {
                "id": "gh-42", "pk": "users", "githubId": 42, "login": "octocat", "xp": 120,
                "createdAt": "2026-12-09T15:00:00+00:00", "hideFromLeaderboard": true,
                "weeklyXp": 60, "weekStart": "2026-12-07", "streak": 2, "longestStreak": 4,
                "lastActiveDate": "2026-12-09", "quizzes": { "basics-quiz": "2026-12-09T15:00:00+00:00" },
                "lessons": { "basics/01-meet-bazaar": "2026-12-09T15:00:00+00:00" },
                "challenges": { "basics-add-apphost": { "passedAt": "2026-12-09T15:00:00+00:00" } },
                "achievements": { "first-lesson": "2026-12-09T15:00:00+00:00" }, "_etag": "etag"
            }
            """, CosmosAcademyStore.JsonOptions)!;
        Assert.Equal(120, user.Xp);
        Assert.Equal("etag", user.ETag);
        Assert.Null(user.AccountGeneration);
        Assert.Equal(Wednesday, user.Lessons["basics/01-meet-bazaar"]);
        Assert.Equal(Wednesday, user.Challenges["basics-add-apphost"].PassedAt);
        Assert.Equal(Wednesday, user.Achievements["first-lesson"]);
        Assert.DoesNotContain("weeklyXp", JsonSerializer.Serialize(user, CosmosAcademyStore.JsonOptions));
    }

    [Fact]
    public void EverySkillMilestoneCanBeEarned()
    {
        var issues = new List<string>();
        foreach (var milestone in Content.Achievements)
        {
            var earnable = milestone.Type switch
            {
                "lessons" => milestone.Count is >= 1 && milestone.Count <= Content.Lessons.Count,
                "challenges" => milestone.Count is >= 1 && milestone.Count <= Content.Challenges.Count,
                "track" => Content.Catalog.Tracks.Any(t => t.Id == milestone.Track && t.Challenges.Count > 0),
                "challenge" => milestone.Challenge is { } id && Content.Challenges.ContainsKey(id),
                _ => false,
            };
            if (!earnable)
            {
                issues.Add($"{milestone.Id}: cannot earn {milestone.Type} {milestone.Track ?? milestone.Challenge ?? milestone.Count?.ToString()}");
            }
        }
        Assert.Empty(issues);

        var trackIds = Content.Achievements.Where(a => a.Type == "track").Select(a => a.Track).Order();
        Assert.Equal(Content.Catalog.Tracks.Select(t => t.Id).Order(), trackIds);

        var user = Progression.NewUser("u", Wednesday);
        foreach (var lesson in Content.Lessons.Keys)
        {
            Progression.CompleteLesson(user, Content, lesson, Wednesday);
        }
        foreach (var challenge in Content.Challenges.Keys)
        {
            Progression.RecordChallengeResult(user, Content, challenge, passed: true, null, Wednesday);
        }
        Assert.Equal(Content.Achievements.Select(a => a.Id).Order(), user.Achievements.Keys.Order());
    }

    [Fact]
    public void FailedAttemptsAreRecordedWithoutXp()
    {
        var user = Progression.NewUser("u", Wednesday);
        var id = Content.Challenges.Keys.First();
        Assert.Equal(0, Progression.RecordChallengeResult(user, Content, id, passed: false, null, Wednesday).Xp);
        Assert.True(Progression.RecordChallengeResult(user, Content, id, passed: true, null, Wednesday).Xp > 0);
        Assert.Equal(0, Progression.RecordChallengeResult(user, Content, id, passed: true, null, Wednesday).Xp);
        Assert.Equal(2, user.Challenges[id].Attempts);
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
        HasKeys(basics, "id", "order", "title", "summary", "lessons", "challenges");
        var lesson = basics.GetProperty("lessons").EnumerateArray().Single(l => l.GetProperty("key").GetString() == "basics/02-add-an-apphost");
        HasKeys(lesson, "key", "id", "title", "order", "xp", "challenge");
        var challenge = basics.GetProperty("challenges").EnumerateArray().Single(c => c.GetProperty("id").GetString() == "basics-add-apphost");
        HasKeys(challenge, "id", "title", "order", "xp", "summary", "principles");
        Assert.Equal(JsonValueKind.Array, challenge.GetProperty("principles").ValueKind);
    }

    [Fact]
    public async Task ProfileAndMilestonesHaveOnlyContractFields()
    {
        var client = await host.SignedInAsync("contract");
        var profile = await Json(await client.GetAsync("/api/me"));
        HasKeys(profile, "login", "name", "avatarUrl", "xp", "lessons", "challenges", "achievements");

        var milestones = await Json(await client.GetAsync("/api/achievements"));
        foreach (var milestone in milestones.EnumerateArray())
        {
            var criterion = milestone.GetProperty("type").GetString() switch
            {
                "lessons" or "challenges" => "count",
                "track" => "track",
                "challenge" => "challenge",
                _ => throw new InvalidOperationException("Unknown milestone type."),
            };
            HasKeys(milestone, "id", "title", "description", "icon", "type", criterion);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/quizzes/basics-quiz/check", new { answers = new[] { 1 } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/leaderboard/all-time")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/me/settings", new { hideFromLeaderboard = true })).StatusCode);
    }

    static void HasKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(), element.EnumerateObject().Select(p => p.Name).Order());

    [Fact]
    public async Task LessonCompletionAwardsXpOnce()
    {
        const string endpoint = "/api/me/lessons/basics/02-add-an-apphost/complete";
        var client = await host.SignedInAsync("lesson-learner");
        var first = await Json(await client.PostAsync(endpoint, null));
        Assert.Equal(20, first.GetProperty("xp").GetInt32());
        Assert.Contains("first-lesson", first.GetProperty("newAchievements").EnumerateArray().Select(a => a.GetString()));

        var writes = host.Store.Writes;
        var again = await Json(await client.PostAsync(endpoint, null));
        Assert.Equal(0, again.GetProperty("xp").GetInt32());
        Assert.Equal(20, again.GetProperty("profile").GetProperty("xp").GetInt32());
        Assert.Equal(writes, host.Store.Writes);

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

        var writes = host.Store.Writes;
        var replay = await Json(await client.PostAsJsonAsync("/api/me/challenges/basics-add-apphost/results",
            new { results = ids.Select(id => new { id, passed = true }), toolVersion = "0.2.0" }));
        Assert.True(replay.GetProperty("alreadyDone").GetBoolean());
        Assert.Equal(0, replay.GetProperty("xp").GetInt32());
        Assert.Equal(writes, host.Store.Writes);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/me/challenges/nope/results", new { results = new[] { new { id = "x", passed = true } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/me/challenges/basics-add-apphost/results", new { results = Array.Empty<object>() })).StatusCode);
    }

    [Fact]
    public async Task StaleCatalogRevisionCannotRecordPassingResults()
    {
        var client = await host.SignedInAsync("stale-catalog");
        var challenge = ContentIndex.Load().Challenges["basics-add-apphost"];
        var results = new[] { "apphost", "builds" }.Concat(challenge.Checks.Select(c => c.Id))
            .Select(id => new { id, passed = true }).ToArray();
        var endpoint = $"/api/me/challenges/{challenge.Id}/results";
        var writes = host.Store.Writes;

        var stale = await client.PostAsJsonAsync(endpoint, new { results, catalogRevision = new string('0', 64) });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("Recheck with the current tool", await stale.Content.ReadAsStringAsync());
        Assert.Equal(writes, host.Store.Writes);

        var current = await Json(await client.PostAsJsonAsync(endpoint, new { results, catalogRevision = challenge.CatalogRevision }));
        Assert.Equal(challenge.Xp, current.GetProperty("xp").GetInt32());
    }

    [Fact]
    public async Task OversizedResultFieldsAreRejectedWithoutWriting()
    {
        var client = await host.SignedInAsync("bounded");
        var writes = host.Store.Writes;
        const string endpoint = "/api/me/challenges/basics-add-apphost/results";
        var longField = new string('x', 129);
        var check = new { id = "builds", passed = true };
        object[] invalid =
        [
            new { results = new[] { check }, toolVersion = longField },
            new { results = new[] { new { id = longField, passed = true } } },
            new { results = Enumerable.Repeat(check, 101).ToArray() },
            new { results = new object?[] { null } },
        ];
        foreach (var body in invalid)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(endpoint, body)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/me/challenges/{longField}/results", new { results = new[] { check } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/me/lessons/basics/{longField}/complete", null)).StatusCode);
        Assert.Equal(writes, host.Store.Writes);
    }

    [Fact]
    public async Task OversizedBodyIsRejectedByKestrel()
    {
        await using var kestrel = new TestHost();
        kestrel.UseKestrel(0);
        var client = await kestrel.SignedInAsync("request-body");
        var writes = kestrel.Store.Writes;
        var body = new StringContent("""{"results":[{"id":"builds","passed":true}]}""" + new string(' ', 33 * 1024), Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/api/me/challenges/basics-add-apphost/results", body);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(writes, kestrel.Store.Writes);
    }

    [Fact]
    public async Task DeletingAndRecreatingAnAccountRevokesItsOldSession()
    {
        var client = await host.SignedInAsync("leaving");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);

        // The replacement has the same GitHub id and creation time, but a different account generation.
        var replacement = await host.SignedInAsync("leaving");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/me/lessons/basics/02-add-an-apphost/complete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync("/api/me")).StatusCode);
        Assert.Equal(0, (await Json(await replacement.GetAsync("/api/me"))).GetProperty("xp").GetInt32());
    }

    [Fact]
    public async Task SigningInMigratesAnExistingAccountWithoutLosingProgress()
    {
        await using var legacy = new TestHost();
        var id = UserDoc.IdFor(legacy.GitHub.User.Id);
        await legacy.Store.UpdateUserAsync(id, _ => new UserDoc
        {
            Id = id, GitHubId = legacy.GitHub.User.Id, Xp = 120,
            Lessons = new() { ["basics/01-meet-bazaar"] = legacy.Time.GetUtcNow() },
            Achievements = new() { ["first-lesson"] = legacy.Time.GetUtcNow(), ["streak-3"] = legacy.Time.GetUtcNow() },
        });

        var tokens = legacy.Services.GetRequiredService<TokenService>();
        var old = new JwtSecurityToken(TokenService.Issuer, claims: [new Claim(JwtRegisteredClaimNames.Sub, id)],
            expires: legacy.Time.GetUtcNow().AddDays(1).UtcDateTime,
            signingCredentials: new SigningCredentials(tokens.SigningKey, SecurityAlgorithms.HmacSha256));
        var client = legacy.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(old));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);

        legacy.GitHub.DevicePollError = "";
        var signIn = await Json(await client.PostAsJsonAsync("/auth/device/poll", new { code = "device-code" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signIn.GetProperty("token").GetString());
        var profile = await Json(await client.GetAsync("/api/me"));
        Assert.Equal(120, profile.GetProperty("xp").GetInt32());
        Assert.Equal("basics/01-meet-bazaar", profile.GetProperty("lessons")[0].GetString());
        HasKeys(profile.GetProperty("achievements"), "first-lesson");
    }

    [Fact]
    public async Task WebSignInRoundTripsThroughGitHub()
    {
        var client = host.NoRedirects();
        client.DefaultRequestHeaders.Host = "not-the-oauth-host.example";
        client.DefaultRequestHeaders.Add("X-Forwarded-Host", "also-not-the-oauth-host.example");
        var start = await client.GetAsync("/auth/github/start?returnTo=" + Uri.EscapeDataString("https://learnaspire.dev/progress/"));
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var authorize = start.Headers.Location!;
        Assert.StartsWith("https://github.com/login/oauth/authorize", authorize.ToString());
        var parameters = System.Web.HttpUtility.ParseQueryString(authorize.Query);
        Assert.Equal("https://api.learnaspire.dev/auth/github/callback", parameters["redirect_uri"]);
        var state = parameters["state"];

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
        var callback = await client.GetAsync($"/auth/github/callback?code=good&state={tampered}");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("https://learnaspire.dev/signin/#error=invalid_state", callback.Headers.Location?.ToString());
    }

    [Theory]
    [InlineData("error=access_denied", "access_denied")]
    [InlineData("error=arbitrary_description", "oauth_failed")]
    [InlineData("code=bad", "oauth_failed")]
    public async Task WebSignInErrorsReturnToSignInPage(string query, string code)
    {
        var state = host.Services.GetRequiredService<TokenService>().CreateState("https://learnaspire.dev/progress/?nonce=123");
        var response = await host.NoRedirects().GetAsync($"/auth/github/callback?{query}&state={state}");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"https://learnaspire.dev/signin/#error={code}", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task ProductionProbeAndUnconfiguredAuth()
    {
        await using var production = new TestHost { Environment = Environments.Production, OAuthConfigured = false };
        var client = production.NoRedirects();
        var probe = await client.GetAsync("/alive");
        Assert.Equal(HttpStatusCode.OK, probe.StatusCode);
        Assert.Equal("", await probe.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/ready")).StatusCode);
        production.Store.Ready = false;
        var notReady = await client.GetAsync("/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, notReady.StatusCode);
        Assert.Equal("", await notReady.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/alive")).StatusCode);

        var status = await Json(await client.GetAsync("/auth/status"));
        Assert.False(status.GetProperty("oauthConfigured").GetBoolean());
        Assert.False(status.GetProperty("devLoginEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/auth/dev", new { login = "octocat" })).StatusCode);

        foreach (var response in new[]
        {
            await client.PostAsync("/auth/device/start", null),
            await client.PostAsJsonAsync("/auth/device/poll", new { code = "device-code" }),
        })
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("auth_unavailable", problem.GetProperty("error").GetString());
            Assert.Contains("learn locally", problem.GetProperty("detail").GetString());
        }
    }

    [Theory]
    [InlineData(false, "192.0.2.1", "192.0.2.2")]
    [InlineData(true, "192.0.2.1", "192.0.2.1")]
    [InlineData(true, "invalid", "192.0.2.2")]
    public void RateLimitUsesCloudflareIpOnlyWhenTrusted(bool trustCloudflare, string header, string expected)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.2");
        context.Request.Headers["CF-Connecting-IP"] = header;
        Assert.Equal(expected, RateLimits.ClientKey(context, trustCloudflare));
    }

    [Fact]
    public async Task GitHubOutageReturnsAWebRedirectAndDeviceJson()
    {
        await using var offline = new TestHost();
        offline.GitHub.Unavailable = true;
        var client = offline.NoRedirects();
        var status = await Json(await client.GetAsync("/auth/status"));
        Assert.True(status.GetProperty("oauthConfigured").GetBoolean());
        Assert.True(status.GetProperty("devLoginEnabled").GetBoolean());

        var state = offline.Services.GetRequiredService<TokenService>().CreateState("https://learnaspire.dev/signin/");
        var callback = await client.GetAsync($"/auth/github/callback?code=good&state={state}");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("https://learnaspire.dev/signin/#error=auth_unavailable", callback.Headers.Location?.ToString());

        var device = await client.PostAsync("/auth/device/start", null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, device.StatusCode);
        Assert.Equal("auth_unavailable", (await device.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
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
