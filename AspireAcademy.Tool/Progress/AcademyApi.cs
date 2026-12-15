using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace AspireAcademy.Tool.Progress;

public sealed class Credentials
{
    public string Api { get; set; } = "";
    public string Token { get; set; } = "";
    public string Login { get; set; } = "";

    internal string? AccountKey
    {
        get
        {
            var parts = Token.Split('.');
            if (parts.Length != 3 || parts.Any(string.IsNullOrEmpty))
            {
                return null;
            }
            try
            {
                // This partitions the local cache only. The API validates the token on each submission.
                using var payload = JsonDocument.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(parts[1]));
                if (payload.RootElement is not { ValueKind: JsonValueKind.Object } claims
                    || !claims.TryGetProperty("sub", out var subject) || subject.ValueKind != JsonValueKind.String
                    || subject.GetString() is not { Length: > 0 } id
                    || !claims.TryGetProperty("account_generation", out var generation) || generation.ValueKind != JsonValueKind.String
                    || !Guid.TryParseExact(generation.GetString(), "N", out var accountGeneration))
                {
                    return null;
                }
                return JsonSerializer.Serialize(new[] { Api.TrimEnd('/'), id, accountGeneration.ToString("N") });
            }
            catch (Exception e) when (e is FormatException or JsonException)
            {
                return null;
            }
        }
    }

    static string FilePath => Path.Combine(LocalProgress.HomeDirectory, "auth.json");
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static Credentials? Load()
    {
        try
        {
            var credentials = JsonSerializer.Deserialize<Credentials>(LocalProgress.ReadSnapshot(FilePath), JsonOptions);
            return credentials is { Api.Length: > 0, Token.Length: > 0, Login.Length: > 0 } ? credentials : null;
        }
        catch (Exception e) when (e is JsonException or FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    // The token is only ever readable by you: the temp file is created owner-only, then moved into place.
    public void Save() => LocalProgress.WriteAtomically(FilePath, JsonSerializer.Serialize(this, JsonOptions), ownerOnly: true);

    public static void Delete() => File.Delete(FilePath);
}

// Talks to the learnaspire.dev API. Everything here is optional: the tool works offline and syncs later.
public sealed class AcademyApi(HttpClient http)
{
    public const string SignInUnavailable = "Sign-in isn't available. You can still learn and save progress locally.";
    public static string DefaultBaseUrl =>
        Environment.GetEnvironmentVariable("ASPIRE_ACADEMY_API") is { Length: > 0 } overridden
            ? overridden.TrimEnd('/')
            : "https://api.learnaspire.dev";

    public static string ToolVersion => typeof(AcademyApi).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public static AcademyApi Create()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        // Cloudflare's browser integrity check blocks requests without a User-Agent.
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"aspire-academy/{ToolVersion}");
        return new(http);
    }

    public sealed record DeviceStart(string Code, string UserCode, string VerificationUri, int ExpiresIn, int Interval);
    sealed record PollResult(string Status, string? Token, string? Login, string? Error);
    public sealed record SyncResult(int Xp, List<string> NewAchievements, bool AlreadyDone, SyncProfile? Profile);
    public sealed record SyncProfile(List<string> Challenges);

    public async Task<Credentials> LoginWithDeviceFlowAsync(string baseUrl, Action<DeviceStart> prompt, CancellationToken ct)
    {
        var start = await ReadAsync<DeviceStart>(await http.PostAsync($"{baseUrl}/auth/device/start", null, ct), ct, signingIn: true);
        prompt(start);
        var interval = TimeSpan.FromSeconds(Math.Max(start.Interval, 5));
        var deadline = DateTimeOffset.UtcNow.AddSeconds(start.ExpiresIn);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(interval, ct);
            PollResult? poll;
            HttpStatusCode statusCode;
            try
            {
                using var response = await http.PostAsJsonAsync($"{baseUrl}/auth/device/poll", new { code = start.Code }, ct);
                statusCode = response.StatusCode;
                if (statusCode == HttpStatusCode.TooManyRequests || (int)statusCode >= 500)
                {
                    interval += TimeSpan.FromSeconds(5);
                    continue;
                }
                poll = response.IsSuccessStatusCode || statusCode == HttpStatusCode.BadRequest
                    ? await response.Content.ReadFromJsonAsync<PollResult>(ct)
                    : null;
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException or JsonException)
            {
                // A dropped connection or a slow cold start shouldn't end sign-in. Try again until the code expires.
                continue;
            }
            if (poll?.Status == "ok" && poll.Token is not null)
            {
                return new Credentials { Api = baseUrl, Token = poll.Token, Login = poll.Login ?? "" };
            }
            if (poll?.Error == "slow_down")
            {
                interval += TimeSpan.FromSeconds(5);
            }
            else if (poll?.Status != "pending")
            {
                throw new InvalidOperationException($"GitHub sign-in didn't complete ({poll?.Error ?? statusCode.ToString()}). Your local progress is kept.");
            }
        }
        throw new TimeoutException($"The sign-in code expired. Run `{Commands.Name} login` again.");
    }

    // Development-only shortcut that the API enables with Auth:AllowDevLogin.
    public async Task<Credentials> DevLoginAsync(string baseUrl, string login, CancellationToken ct)
    {
        var result = await ReadAsync<PollResult>(await http.PostAsJsonAsync($"{baseUrl}/auth/dev", new { login }, ct), ct, signingIn: true);
        return new Credentials { Api = baseUrl, Token = result.Token!, Login = result.Login ?? login };
    }

    public async Task<SyncResult> SubmitAsync(Credentials credentials, string challengeId, LocalProgress.PassEvidence evidence, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{credentials.Api}/api/me/challenges/{Uri.EscapeDataString(challengeId)}/results")
        {
            Content = JsonContent.Create(new
            {
                results = evidence.CheckIds.Select(id => new { id, passed = true }),
                toolVersion = evidence.ToolVersion,
                catalogRevision = evidence.CatalogRevision,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.Token);
        return await ReadAsync<SyncResult>(await http.SendAsync(request, ct), ct);
    }

    public async Task<JsonElement> GetProfileAsync(Credentials credentials, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{credentials.Api}/api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.Token);
        return await ReadAsync<JsonElement>(await http.SendAsync(request, ct), ct);
    }

    static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct, bool signingIn = false)
    {
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new UnauthorizedAccessException($"Your sign-in expired. Run `{Commands.Name} login` again.");
            }
            if (!response.IsSuccessStatusCode)
            {
                var message = signingIn && response.StatusCode == HttpStatusCode.ServiceUnavailable
                    ? SignInUnavailable
                    : $"learnaspire.dev returned HTTP {(int)response.StatusCode} ({response.StatusCode}).";
                throw new HttpRequestException(message, null, response.StatusCode);
            }
            return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException("learnaspire.dev returned an empty response.");
        }
    }
}
