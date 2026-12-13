extern alias tool;

using System.Net;
using System.Text;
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
    bool serverDown;

    public SyncTests() => Environment.SetEnvironmentVariable("ASPIRE_ACADEMY_HOME", home);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("ASPIRE_ACADEMY_HOME", TestHome.Path);
        Directory.Delete(home, recursive: true);
    }

    Academy CreateAcademy() =>
        new(Catalog.Load(Repo.Curriculum), home, new AcademyApi(new HttpClient(new FakeApi(this))));

    sealed class FakeApi(SyncTests test) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (test.serverDown)
            {
                throw new HttpRequestException("connection refused");
            }
            test.posted.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"xp":100,"newAchievements":[],"alreadyDone":false}""", Encoding.UTF8, "application/json"),
            });
        }
    }

    static void PassLocally(params string[] ids) =>
        LocalProgress.Update(local =>
        {
            foreach (var id in ids)
            {
                local.MarkPassed(id);
            }
        });

    [Fact]
    public async Task SignedOutSyncSendsNothing()
    {
        PassLocally("basics-add-apphost");
        var note = await CreateAcademy().SyncAsync();
        Assert.Contains("aspire-academy login", note);
        Assert.Empty(posted);
    }

    [Fact]
    public async Task OfflinePassesQueueAndSyncOnceWhenTheServerIsBack()
    {
        var academy = CreateAcademy();
        PassLocally("basics-add-apphost", "basics-service-defaults");

        serverDown = true;
        var failed = await academy.LoginAsync(new Credentials { Api = "http://api.test", Token = "t", Login = "ada" });
        Assert.Contains("will sync next time", failed);
        Assert.Empty(LocalProgress.Load().Synced);

        serverDown = false;
        var synced = await academy.SyncAsync();
        Assert.Contains("Synced 2 challenge(s)", synced);
        Assert.Equal(["/api/me/challenges/basics-add-apphost/results", "/api/me/challenges/basics-service-defaults/results"], posted);

        Assert.Null(await academy.SyncAsync());
        Assert.Equal(2, posted.Count);
    }
}
