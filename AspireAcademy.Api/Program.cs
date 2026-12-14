using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using AspireAcademy.Api.Auth;
using AspireAcademy.Api.Content;
using AspireAcademy.Api.Data;
using AspireAcademy.Api.Endpoints;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Azure.Cosmos;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 32 * 1024);

builder.AddAzureCosmosClient("cosmos", configureClientOptions: (_, options) =>
    options.UseSystemTextJsonSerializerWithOptions = CosmosAcademyStore.JsonOptions);
builder.Services.AddSingleton<IAcademyStore, CosmosAcademyStore>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => ContentIndex.Load(builder.Configuration["Curriculum:Path"]));
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<AllowedOrigins>();
builder.Services.AddHttpClient<GitHubClient>();
var trustCloudflare = builder.Configuration.GetValue<bool>("Ingress:TrustCloudflare");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<TokenService, TimeProvider>((options, tokens, time) =>
    {
        options.MapInboundClaims = false;
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userId = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub);
                var claim = context.Principal?.FindFirstValue(TokenService.GenerationClaim);
                if (userId is null || !Guid.TryParseExact(claim, "N", out var generation))
                {
                    context.Fail("Sign in again.");
                    return;
                }

                var store = context.HttpContext.RequestServices.GetRequiredService<IAcademyStore>();
                var user = await store.GetUserAsync(userId, context.HttpContext.RequestAborted);
                if (user is null || user.AccountGeneration != generation)
                {
                    context.Fail("Sign in again.");
                    return;
                }
                context.HttpContext.Features.Set(user);
            },
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = TokenService.Issuer,
            ValidateAudience = false,
            IssuerSigningKey = tokens.SigningKey,
            // Same clock that issues tokens, so tests with a fake clock don't start failing when real time passes expiry.
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                var now = time.GetUtcNow().UtcDateTime;
                var skew = TimeSpan.FromMinutes(5);
                return expires is { } e && now < e + skew && (notBefore is not { } nb || now >= nb - skew);
            },
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .SetIsOriginAllowed(origin => AllowedOrigins.FromConfiguration(builder.Configuration).Contains(origin.TrimEnd('/')))
    .AllowAnyHeader()
    .AllowAnyMethod()));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(RateLimits.ClientKey(context, trustCloudflare),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy(RateLimits.Auth, context =>
        RateLimitPartition.GetFixedWindowLimiter(RateLimits.ClientKey(context, trustCloudflare),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
if (!app.Environment.IsDevelopment())
{
    app.MapGet("/alive", () => Results.Ok()).DisableRateLimiting();
}
app.MapGet("/", () => Results.Ok(new { name = "Aspire Academy API", site = "https://learnaspire.dev" }));
app.MapGet("/ready", async (IAcademyStore store, CancellationToken ct) =>
{
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(10));
    try
    {
        return await store.IsReadyAsync(timeout.Token) ? Results.Ok() : Results.StatusCode(503);
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
        return Results.StatusCode(503);
    }
});
app.MapAuthEndpoints();
app.MapProgressEndpoints();

if (app.Configuration.GetValue("Cosmos:CreateIfNotExists", app.Environment.IsDevelopment()))
{
    // The emulator starts empty. In Azure the AppHost provisions the database and container.
    var cosmos = app.Services.GetRequiredService<CosmosClient>();
    var database = await cosmos.CreateDatabaseIfNotExistsAsync(app.Configuration["Cosmos:Database"] ?? "academy");
    await database.Database.CreateContainerIfNotExistsAsync(app.Configuration["Cosmos:Container"] ?? "academy", "/pk");
}

app.Run();

public sealed class AllowedOrigins(IConfiguration configuration)
{
    public static HashSet<string> FromConfiguration(IConfiguration configuration)
    {
        var origins = (configuration["Cors:Origins"] ?? "")
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(o => o.TrimEnd('/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // In local runs the AppHost passes the site's URLs as services__site__<endpoint>__0.
        foreach (var (key, value) in configuration.AsEnumerable())
        {
            if (key.StartsWith("services:site:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(value, UriKind.Absolute, out var uri))
            {
                origins.Add(uri.GetLeftPart(UriPartial.Authority));
            }
        }
        return origins;
    }

    public string? GetAllowedOrigin(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" &&
        string.IsNullOrEmpty(uri.UserInfo) && FromConfiguration(configuration).Contains(uri.GetLeftPart(UriPartial.Authority))
            ? uri.GetLeftPart(UriPartial.Authority)
            : null;

    public string DefaultSiteOrigin => GetAllowedOrigin(configuration["Auth:SiteOrigin"]) ?? FromConfiguration(configuration).FirstOrDefault(origin =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Authority.Length > 0)
        ?? "https://learnaspire.dev";
}

public static class RateLimits
{
    public const string Auth = "auth";

    public static string ClientKey(HttpContext context, bool trustCloudflare) =>
        trustCloudflare && context.Request.Headers["CF-Connecting-IP"] is { Count: 1 } values &&
        IPAddress.TryParse(values[0], out var clientIp)
            ? clientIp.ToString()
            : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}

public partial class Program;
