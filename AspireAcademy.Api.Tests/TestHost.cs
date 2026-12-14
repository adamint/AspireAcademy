using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AspireAcademy.Api.Auth;
using AspireAcademy.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace AspireAcademy.Api.Tests;

public sealed class InMemoryAcademyStore : IAcademyStore
{
    readonly Dictionary<string, string> users = [];
    readonly Lock gate = new();
    public int Writes { get; private set; }
    public bool Ready { get; set; } = true;

    public Task<bool> IsReadyAsync(CancellationToken ct) => Task.FromResult(Ready);

    // Round-trips through JSON so tests catch serialization problems the real store would hit.
    static T Copy<T>(string json) => JsonSerializer.Deserialize<T>(json, CosmosAcademyStore.JsonOptions)!;
    static string Json<T>(T value) => JsonSerializer.Serialize(value, CosmosAcademyStore.JsonOptions);

    public Task<UserDoc?> GetUserAsync(string id, CancellationToken ct = default)
    {
        lock (gate)
        {
            return Task.FromResult(users.TryGetValue(id, out var json) ? Copy<UserDoc>(json) : null);
        }
    }

    public Task<UserDoc> UpdateUserAsync(string id, Func<UserDoc?, UserDoc?> change, CancellationToken ct = default, UserDoc? snapshot = null)
    {
        lock (gate)
        {
            var existing = users.TryGetValue(id, out var json) ? Copy<UserDoc>(json) : null;
            if (change(existing) is { } updated)
            {
                users[id] = Json(updated);
                Writes++;
            }
            return Task.FromResult(Copy<UserDoc>(users[id]));
        }
    }

    public Task<bool> DeleteUserAsync(UserDoc snapshot, CancellationToken ct = default)
    {
        lock (gate)
        {
            return Task.FromResult(users.TryGetValue(snapshot.Id, out var json)
                && Copy<UserDoc>(json).AccountGeneration == snapshot.AccountGeneration
                && users.Remove(snapshot.Id));
        }
    }
}

// Answers the handful of GitHub endpoints sign-in uses.
public sealed class FakeGitHub : HttpMessageHandler
{
    public string DevicePollError { get; set; } = "authorization_pending";
    public bool Unavailable { get; set; }
    public GitHubUser User { get; set; } = new(42, "octocat", "The Octocat", "https://avatars.githubusercontent.com/u/42");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Unavailable)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
        var url = request.RequestUri!.ToString();
        var form = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        object body = url switch
        {
            "https://github.com/login/device/code" => new { device_code = "dev-123", user_code = "ABCD-1234", verification_uri = "https://github.com/login/device", expires_in = 900, interval = 5 },
            "https://github.com/login/oauth/access_token" when form.Contains("device_code") =>
                DevicePollError == "" ? new { access_token = "gho_device" } : new { error = DevicePollError },
            "https://github.com/login/oauth/access_token" when form.Contains("code=good") => new { access_token = "gho_web" },
            "https://github.com/login/oauth/access_token" => new { error = "bad_verification_code" },
            "https://api.github.com/user" => new { id = User.Id, login = User.Login, name = User.Name, avatar_url = User.AvatarUrl },
            _ => throw new InvalidOperationException($"Unexpected GitHub call {url}"),
        };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }
}

public sealed class TestHost : WebApplicationFactory<Program>
{
    public InMemoryAcademyStore Store { get; } = new();
    public FakeGitHub GitHub { get; } = new();
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.Zero));
    public string Environment { get; init; } = Environments.Development;
    public bool OAuthConfigured { get; init; } = true;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environment);
        builder.UseSetting("ConnectionStrings:cosmos", "AccountEndpoint=https://localhost:8081/;AccountKey=C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw==");
        builder.UseSetting("Cosmos:CreateIfNotExists", "false");
        builder.UseSetting("Jwt:Key", "test-key-that-is-long-enough-for-hmac-sha256!!");
        builder.UseSetting("GitHub:ClientId", OAuthConfigured ? "client-id" : "");
        builder.UseSetting("GitHub:ClientSecret", OAuthConfigured ? "client-secret" : "");
        builder.UseSetting("Cors:Origins", "https://learnaspire.dev");
        builder.UseSetting("Auth:ApiOrigin", "https://api.learnaspire.dev");
        builder.UseSetting("Auth:SiteOrigin", "https://learnaspire.dev");
        builder.UseSetting("Auth:AllowDevLogin", "true");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAcademyStore>();
            services.AddSingleton<IAcademyStore>(Store);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.RemoveAll<GitHubClient>();
            services.AddSingleton(_ => new HttpClient(GitHub));
            services.AddSingleton<GitHubClient>();
        });
    }

    public HttpClient NoRedirects() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public async Task<HttpClient> SignedInAsync(string login = "ada")
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/auth/dev", new { login });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
