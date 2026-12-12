using AspireAcademy.Api.Data;
using AspireAcademy.Api.Gamification;

namespace AspireAcademy.Api.Auth;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/auth").RequireRateLimiting(RateLimits.Auth);

        // Site sign-in: /auth/github/start?returnTo=https://learnaspire.dev/... -> GitHub -> callback -> returnTo#token=...
        auth.MapGet("/github/start", (string? returnTo, HttpRequest request, GitHubClient github, TokenService tokens, AllowedOrigins origins) =>
        {
            if (!github.IsConfigured)
            {
                return Results.Problem("GitHub sign-in isn't configured on this server.", statusCode: 503);
            }
            if (returnTo is null || !origins.IsAllowedReturnUrl(returnTo))
            {
                return Results.BadRequest(new { error = "returnTo must be a page on the site." });
            }
            return Results.Redirect(github.AuthorizeUrl(CallbackUrl(request), tokens.CreateState(returnTo)));
        });

        auth.MapGet("/github/callback", async (string? code, string? state, HttpRequest request, GitHubClient github, TokenService tokens, IAcademyStore store, TimeProvider time, CancellationToken ct) =>
        {
            var returnTo = tokens.ReadState(state);
            if (returnTo is null || string.IsNullOrEmpty(code))
            {
                return Results.BadRequest(new { error = "Sign-in expired or was tampered with. Try again." });
            }
            var token = await github.ExchangeCodeAsync(code, CallbackUrl(request), ct);
            if (token.AccessToken is null)
            {
                return Results.Redirect($"{returnTo}#error={Uri.EscapeDataString(token.Error ?? "denied")}");
            }
            var user = await SignInAsync(await github.GetUserAsync(token.AccessToken, ct), store, time, ct);
            return Results.Redirect($"{returnTo}#token={tokens.IssueToken(user.Id, user.Login)}");
        });

        // CLI and MCP sign-in: GitHub's device flow, proxied so the CLI only ever holds an Academy token.
        auth.MapPost("/device/start", async (GitHubClient github, CancellationToken ct) =>
        {
            if (!github.IsConfigured)
            {
                return Results.Problem("GitHub sign-in isn't configured on this server.", statusCode: 503);
            }
            var device = await github.StartDeviceFlowAsync(ct);
            return Results.Ok(new { device.Code, device.UserCode, device.VerificationUri, device.ExpiresIn, device.Interval });
        });

        auth.MapPost("/device/poll", async (DevicePoll body, GitHubClient github, TokenService tokens, IAcademyStore store, TimeProvider time, CancellationToken ct) =>
        {
            var token = await github.PollDeviceFlowAsync(body.Code, ct);
            if (token.AccessToken is null)
            {
                // authorization_pending and slow_down mean "keep polling"; anything else is final.
                var pending = token.Error is "authorization_pending" or "slow_down";
                return Results.Json(new { status = pending ? "pending" : "failed", error = token.Error }, statusCode: pending ? 202 : 400);
            }
            var user = await SignInAsync(await github.GetUserAsync(token.AccessToken, ct), store, time, ct);
            return Results.Ok(new { status = "ok", token = tokens.IssueToken(user.Id, user.Login), user.Login });
        });

        // Local development and smoke tests only. Never enabled outside Development.
        if (app.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment() &&
            app.ServiceProvider.GetRequiredService<IConfiguration>().GetValue<bool>("Auth:AllowDevLogin"))
        {
            auth.MapPost("/dev", async (DevLogin body, TokenService tokens, IAcademyStore store, TimeProvider time, CancellationToken ct) =>
            {
                var fakeId = 1_000_000_000L + BitConverter.ToUInt32(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body.Login))) % 1_000_000;
                var user = await SignInAsync(new GitHubUser(fakeId, body.Login, body.Login, null), store, time, ct);
                return Results.Ok(new { token = tokens.IssueToken(user.Id, user.Login), user.Login });
            });
        }
    }

    static string CallbackUrl(HttpRequest request) => $"{request.Scheme}://{request.Host}/auth/github/callback";

    static Task<UserDoc> SignInAsync(GitHubUser gitHub, IAcademyStore store, TimeProvider time, CancellationToken ct) =>
        store.UpdateUserAsync(UserDoc.IdFor(gitHub.Id), existing =>
        {
            var user = existing ?? Progression.NewUser(UserDoc.IdFor(gitHub.Id), time.GetUtcNow());
            user.GitHubId = gitHub.Id;
            user.Login = gitHub.Login;
            user.Name = gitHub.Name;
            user.AvatarUrl = gitHub.AvatarUrl;
            return user;
        }, ct);

    public sealed record DevicePoll(string Code);
    public sealed record DevLogin(string Login);
}
