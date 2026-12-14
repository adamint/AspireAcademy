using System.Text.Json;
using AspireAcademy.Api.Data;
using AspireAcademy.Api.Gamification;

namespace AspireAcademy.Api.Auth;

public static class AuthEndpoints
{
    const string AuthUnavailable = "GitHub sign-in is unavailable. You can still learn locally.";

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/auth").RequireRateLimiting(RateLimits.Auth);
        var configuration = app.ServiceProvider.GetRequiredService<IConfiguration>();
        var environment = app.ServiceProvider.GetRequiredService<IHostEnvironment>();
        var devLoginEnabled = environment.IsDevelopment() &&
            configuration.GetValue<bool>("Auth:AllowDevLogin");
        var callbackUrl = CallbackUrl(configuration["Auth:ApiOrigin"], environment.IsDevelopment());

        auth.MapGet("/status", (GitHubClient github) => new { oauthConfigured = github.IsConfigured && callbackUrl is not null, devLoginEnabled });

        // Site sign-in: /auth/github/start?returnTo=https://learnaspire.dev/... -> GitHub -> callback -> returnTo#token=...
        auth.MapGet("/github/start", (string? returnTo, GitHubClient github, TokenService tokens, AllowedOrigins origins) =>
        {
            if (!github.IsConfigured || callbackUrl is null)
            {
                return Unavailable();
            }
            if (returnTo is null || origins.GetAllowedOrigin(returnTo) is null || new Uri(returnTo).Fragment.Length != 0)
            {
                return Results.BadRequest(new { error = "returnTo must be a page on the site." });
            }
            return Results.Redirect(github.AuthorizeUrl(callbackUrl, tokens.CreateState(new Uri(returnTo).AbsoluteUri)));
        });

        auth.MapGet("/github/callback", async (string? code, string? state, string? error, GitHubClient github, TokenService tokens, AllowedOrigins origins, IAcademyStore store, TimeProvider time, CancellationToken ct) =>
        {
            var returnTo = tokens.ReadState(state);
            if (returnTo is null || origins.GetAllowedOrigin(returnTo) is not { } origin)
            {
                return SignInError(origins.DefaultSiteOrigin, "invalid_state");
            }
            if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
            {
                return SignInError(origin, ErrorCode(error));
            }
            if (!github.IsConfigured || callbackUrl is null)
            {
                return SignInError(origin, "auth_unavailable");
            }

            GitHubUser gitHubUser;
            try
            {
                var token = await github.ExchangeCodeAsync(code, callbackUrl, ct);
                if (token.AccessToken is null)
                {
                    return SignInError(origin, ErrorCode(token.Error));
                }
                gitHubUser = await github.GetUserAsync(token.AccessToken, ct);
            }
            catch (Exception ex) when (IsGitHubFailure(ex, ct))
            {
                return SignInError(origin, "auth_unavailable");
            }
            var user = await SignInAsync(gitHubUser, store, time, ct);
            return Results.Redirect($"{returnTo}#token={tokens.IssueToken(user)}");
        });

        // CLI and MCP sign-in: GitHub's device flow, proxied so the CLI only ever holds an Academy token.
        auth.MapPost("/device/start", async (GitHubClient github, CancellationToken ct) =>
        {
            if (!github.IsConfigured)
            {
                return Unavailable();
            }
            try
            {
                var device = await github.StartDeviceFlowAsync(ct);
                return Results.Ok(new { device.Code, device.UserCode, device.VerificationUri, device.ExpiresIn, device.Interval });
            }
            catch (Exception ex) when (IsGitHubFailure(ex, ct))
            {
                return Unavailable();
            }
        });

        auth.MapPost("/device/poll", async (DevicePoll body, GitHubClient github, TokenService tokens, IAcademyStore store, TimeProvider time, CancellationToken ct) =>
        {
            if (!github.IsConfigured)
            {
                return Unavailable();
            }
            if (body.Code is not { Length: > 0 and <= 256 })
            {
                return Results.BadRequest(new { status = "failed", error = "invalid_device_code" });
            }
            GitHubUser gitHubUser;
            try
            {
                var token = await github.PollDeviceFlowAsync(body.Code, ct);
                if (token.AccessToken is null)
                {
                    // authorization_pending and slow_down mean "keep polling"; anything else is final.
                    var pending = token.Error is "authorization_pending" or "slow_down";
                    return Results.Json(new { status = pending ? "pending" : "failed", error = token.Error }, statusCode: pending ? 202 : 400);
                }
                gitHubUser = await github.GetUserAsync(token.AccessToken, ct);
            }
            catch (Exception ex) when (IsGitHubFailure(ex, ct))
            {
                return Unavailable();
            }
            var user = await SignInAsync(gitHubUser, store, time, ct);
            return Results.Ok(new { status = "ok", token = tokens.IssueToken(user), user.Login });
        });

        // Local development and smoke tests only. Never enabled outside Development.
        if (devLoginEnabled)
        {
            auth.MapPost("/dev", async (DevLogin body, TokenService tokens, IAcademyStore store, TimeProvider time, CancellationToken ct) =>
            {
                if (body.Login is not { Length: > 0 and <= 128 } || string.IsNullOrWhiteSpace(body.Login))
                {
                    return Results.BadRequest(new { error = "Enter a login of at most 128 characters." });
                }
                var fakeId = 1_000_000_000L + BitConverter.ToUInt32(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body.Login))) % 1_000_000;
                var user = await SignInAsync(new GitHubUser(fakeId, body.Login, body.Login, null), store, time, ct);
                return Results.Ok(new { token = tokens.IssueToken(user), user.Login });
            });
        }
    }

    static string? CallbackUrl(string? origin, bool development) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
        (uri.Scheme == "https" || (development && uri.Scheme == "http")) &&
        uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.UserInfo) &&
        string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
            ? $"{uri.GetLeftPart(UriPartial.Authority)}/auth/github/callback"
            : null;

    static IResult SignInError(string origin, string code) => Results.Redirect($"{origin}/signin/#error={code}");

    static string ErrorCode(string? error) => error == "access_denied" ? "access_denied" : "oauth_failed";

    static IResult Unavailable() => Results.Problem(title: "Sign-in unavailable", detail: AuthUnavailable, statusCode: 503,
        extensions: new Dictionary<string, object?> { ["error"] = "auth_unavailable" });

    static bool IsGitHubFailure(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested);

    static Task<UserDoc> SignInAsync(GitHubUser gitHub, IAcademyStore store, TimeProvider time, CancellationToken ct) =>
        store.UpdateUserAsync(UserDoc.IdFor(gitHub.Id), existing =>
        {
            var user = existing ?? Progression.NewUser(UserDoc.IdFor(gitHub.Id), time.GetUtcNow());
            if (existing is { AccountGeneration: not null } &&
                user.GitHubId == gitHub.Id && user.Login == gitHub.Login && user.Name == gitHub.Name && user.AvatarUrl == gitHub.AvatarUrl)
            {
                return null;
            }
            user.AccountGeneration ??= Guid.NewGuid();
            user.GitHubId = gitHub.Id;
            user.Login = gitHub.Login;
            user.Name = gitHub.Name;
            user.AvatarUrl = gitHub.AvatarUrl;
            return user;
        }, ct);

    public sealed record DevicePoll(string Code);
    public sealed record DevLogin(string Login);
}
