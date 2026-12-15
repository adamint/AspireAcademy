extern alias tool;

using System.Net;
using System.Text;
using System.Text.Json;
using tool::AspireAcademy.Tool;
using tool::AspireAcademy.Tool.Curriculum;
using tool::AspireAcademy.Tool.Progress;

namespace AspireAcademy.Tool.Tests;

// Uses ASPIRE_ACADEMY_HOME, which is process-wide, so these run one at a time.
[Collection(nameof(SyncTests))]
[CollectionDefinition(nameof(SyncTests), DisableParallelization = true)]
public class SyncTests : IDisposable
{
    readonly string home = Directory.CreateTempSubdirectory("aa-home-").FullName;
    readonly List<string> posted = [];
    readonly List<string> tokens = [];
    readonly List<string> bodies = [];
    Func<HttpRequestMessage, HttpStatusCode>? respond;
    bool serverDown;

    public SyncTests() => Environment.SetEnvironmentVariable("ASPIRE_ACADEMY_HOME", home);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("ASPIRE_ACADEMY_HOME", TestHome.Path);
        Directory.Delete(home, recursive: true);
    }

    Academy CreateAcademy() =>
        new(Catalog.Load(Repo.Curriculum), home, new AcademyApi(new HttpClient(new FakeApi(this))));

    static Credentials Account(string login = "ada", string subject = "github:1", string? generation = null, string signature = "dA")
    {
        var claims = JsonSerializer.SerializeToUtf8Bytes(new
        {
            sub = subject,
            account_generation = generation ?? "11111111111111111111111111111111",
        });
        return new Credentials
        {
            Api = "http://api.test",
            Login = login,
            Token = $"e30.{System.Buffers.Text.Base64Url.EncodeToString(claims)}.{signature}",
        };
    }

    sealed class FakeApi(SyncTests test) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (test.serverDown)
            {
                throw new HttpRequestException("connection refused");
            }
            test.posted.Add(request.RequestUri!.AbsolutePath);
            test.tokens.Add(request.Headers.Authorization?.Parameter ?? "");
            test.bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            return new HttpResponseMessage(test.respond?.Invoke(request) ?? HttpStatusCode.OK)
            {
                Content = new StringContent("""{"xp":100,"newAchievements":[],"alreadyDone":false}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    static void PassLocally(params string[] ids) =>
        LocalProgress.Update(local =>
        {
            foreach (var id in ids)
            {
                local.MarkPassed(id, ["apphost", "builds", "original-check"], "original-revision");
            }
        });

    [Fact]
    public async Task SignedOutSyncSendsNothing()
    {
        PassLocally("basics-add-apphost");
        var note = await CreateAcademy().SyncAsync();
        Assert.Contains($"{Commands.Name} login", note);
        Assert.Empty(posted);
    }

    [Fact]
    public async Task OfflinePassesQueueAndSyncOnceWhenTheServerIsBack()
    {
        var academy = CreateAcademy();
        PassLocally("basics-add-apphost", "basics-service-defaults");

        serverDown = true;
        var failed = await academy.LoginAsync(Account());
        Assert.Contains("will retry next time", failed);
        Assert.Empty(LocalProgress.Load().SyncedByAccount);

        serverDown = false;
        var synced = await academy.SyncAsync();
        Assert.Contains("Synced 2 challenge(s)", synced);
        Assert.Equal(["/api/me/challenges/basics-add-apphost/results", "/api/me/challenges/basics-service-defaults/results"], posted);

        Assert.Null(await academy.SyncAsync());
        Assert.Equal(2, posted.Count);
    }

    [Fact]
    public async Task RejectedItemDoesNotBlockLaterStoredPasses()
    {
        PassLocally("retired-challenge", "basics-add-apphost");
        Account().Save();
        respond = request => request.RequestUri!.AbsolutePath.Contains("retired-challenge")
            ? HttpStatusCode.NotFound : HttpStatusCode.OK;

        var note = await CreateAcademy().SyncAsync();

        Assert.Contains("Synced 1 challenge(s)", note);
        Assert.Contains("will retry next time", note);
        using var body = JsonDocument.Parse(bodies[1]);
        Assert.Equal("original-revision", body.RootElement.GetProperty("catalogRevision").GetString());
        Assert.Equal(new[] { "apphost", "builds", "original-check" }, body.RootElement.GetProperty("results")
            .EnumerateArray().Select(check => check.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task SyncFinishingAfterLoginOnlyMarksTheOriginalAccount()
    {
        PassLocally("basics-add-apphost");
        var first = Account();
        var second = Account("grace", "github:2");
        first.Save();
        respond = _ =>
        {
            Academy.Logout();
            second.Save();
            return HttpStatusCode.OK;
        };
        var academy = CreateAcademy();

        Assert.Contains("to ada", await academy.SyncAsync());
        respond = null;
        Assert.Contains("to grace", await academy.SyncAsync());
        Assert.Null(await academy.SyncAsync());
        Assert.Equal([first.Token, second.Token], tokens);
    }

    [Fact]
    public async Task RecreatedAccountSyncsAgainButARenamedAccountDoesNot()
    {
        PassLocally("basics-add-apphost");
        var academy = CreateAcademy();
        await academy.LoginAsync(Account());

        await academy.LoginAsync(Account(login: "ada-renamed", signature: "bmV3"));
        Assert.Single(posted);

        await academy.LoginAsync(Account(login: "ada-renamed", generation: "22222222222222222222222222222222"));
        Assert.Equal(2, posted.Count);
        Assert.Null(await academy.SyncAsync());
    }

    [Fact]
    public async Task TokenWithoutAccountClaimsRequiresSigningInAgain()
    {
        PassLocally("basics-add-apphost");
        new Credentials { Api = "http://api.test", Token = "e30.e30.dA", Login = "ada" }.Save();

        Assert.Contains("login` again", await CreateAcademy().SyncAsync());
        Assert.Empty(posted);
    }

    [Fact]
    public async Task OldPassesStillCountLocallyButNeedARecheckToSync()
    {
        File.WriteAllText(Path.Combine(home, "progress.json"),
            """{"passed":{"basics-add-apphost":"2026-12-14T00:00:00Z"},"synced":["basics-add-apphost"]}""");
        Account().Save();
        var academy = CreateAcademy();

        Assert.Contains("Challenges passed: 1/", academy.Status());
        Assert.Contains("older tool", await academy.SyncAsync());
        Assert.Empty(posted);
    }

    [Fact]
    public void CorruptProgressIsPreservedBeforeWriting()
    {
        var path = Path.Combine(home, "progress.json");
        File.WriteAllText(path, "{broken");

        Assert.Empty(LocalProgress.Load().Passed);
        PassLocally("basics-add-apphost");

        Assert.Equal("{broken", File.ReadAllText(Assert.Single(Directory.GetFiles(home, "progress.corrupt-*.json"))));
        Assert.Empty(Directory.GetFiles(home, "*.tmp"));
        Assert.Contains("basics-add-apphost", LocalProgress.Load().Passes.Keys);
    }

    [Fact]
    public async Task UnavailableSignInDoesNotExposeTheResponseBody()
    {
        respond = _ => HttpStatusCode.ServiceUnavailable;
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateAcademy().Api.LoginWithDeviceFlowAsync("http://api.test", _ => Assert.Fail("Unexpected device code"), default));

        Assert.Equal("Sign-in isn't available. You can still learn and save progress locally.", error.Message);
    }
}
