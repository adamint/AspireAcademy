using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AspireAcademy.Api.Auth;

public sealed record GitHubUser(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("login")] string Login,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("avatar_url")] string? AvatarUrl);

public sealed record DeviceCode(
    [property: JsonPropertyName("device_code")] string Code,
    [property: JsonPropertyName("user_code")] string UserCode,
    [property: JsonPropertyName("verification_uri")] string VerificationUri,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("interval")] int Interval);

public sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("error")] string? Error);

// The OAuth app needs no scopes: sign-in only reads the public profile.
public sealed class GitHubClient(HttpClient http, IConfiguration configuration)
{
    public string ClientId => configuration["GitHub:ClientId"] ?? throw new InvalidOperationException("Missing GitHub:ClientId.");
    string ClientSecret => configuration["GitHub:ClientSecret"] ?? throw new InvalidOperationException("Missing GitHub:ClientSecret.");

    public bool IsConfigured => !string.IsNullOrEmpty(configuration["GitHub:ClientId"]) && !string.IsNullOrEmpty(configuration["GitHub:ClientSecret"]);

    public string AuthorizeUrl(string redirectUri, string state) =>
        $"https://github.com/login/oauth/authorize?client_id={Uri.EscapeDataString(ClientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}&state={Uri.EscapeDataString(state)}&allow_signup=true";

    public Task<TokenResponse> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct) =>
        PostFormAsync<TokenResponse>("https://github.com/login/oauth/access_token", new()
        {
            ["client_id"] = ClientId,
            ["client_secret"] = ClientSecret,
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
        }, ct);

    public Task<DeviceCode> StartDeviceFlowAsync(CancellationToken ct) =>
        PostFormAsync<DeviceCode>("https://github.com/login/device/code", new() { ["client_id"] = ClientId }, ct);

    public Task<TokenResponse> PollDeviceFlowAsync(string deviceCode, CancellationToken ct) =>
        PostFormAsync<TokenResponse>("https://github.com/login/oauth/access_token", new()
        {
            ["client_id"] = ClientId,
            ["device_code"] = deviceCode,
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
        }, ct);

    public async Task<GitHubUser> GetUserAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.UserAgent.ParseAdd("learnaspire.dev");
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<GitHubUser>(ct) ?? throw new JsonException("Missing GitHub user.");
    }

    async Task<T> PostFormAsync<T>(string url, Dictionary<string, string> form, CancellationToken ct) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException("Missing GitHub response.");
    }
}
