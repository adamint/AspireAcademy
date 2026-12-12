using System.Threading.RateLimiting;
using AspireAcademy.Api.Auth;
using AspireAcademy.Api.Content;
using AspireAcademy.Api.Data;
using AspireAcademy.Api.Endpoints;
using AspireAcademy.Api.Gamification;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Azure.Cosmos;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddAzureCosmosClient("cosmos", configureClientOptions: (_, options) =>
    options.UseSystemTextJsonSerializerWithOptions = CosmosAcademyStore.JsonOptions);
builder.Services.AddSingleton<IAcademyStore, CosmosAcademyStore>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => ContentIndex.Load(builder.Configuration["Curriculum:Path"]));
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<AllowedOrigins>();
builder.Services.AddSingleton<LeaderboardService>();
builder.Services.AddHostedService<LeaderboardRefresher>();
builder.Services.AddHttpClient<GitHubClient>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<TokenService, TimeProvider>((options, tokens, time) =>
    {
        options.MapInboundClaims = false;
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
        RateLimitPartition.GetFixedWindowLimiter(RateLimits.ClientKey(context),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy(RateLimits.Auth, context =>
        RateLimitPartition.GetFixedWindowLimiter(RateLimits.ClientKey(context),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    // Container Apps ingress terminates TLS, so the callback URL needs the original scheme and host.
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapGet("/", () => Results.Ok(new { name = "Aspire Academy API", site = "https://learnaspire.dev" }));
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

    public bool IsAllowedReturnUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && FromConfiguration(configuration).Contains(uri.GetLeftPart(UriPartial.Authority));
}

public static class RateLimits
{
    public const string Auth = "auth";

    // Behind Cloudflare the client address is in CF-Connecting-IP. Someone bypassing Cloudflare can set it
    // themselves, but that only lets them pick their own bucket, which rotating IPs already allows.
    public static string ClientKey(HttpContext context) =>
        context.Request.Headers["CF-Connecting-IP"].FirstOrDefault()
        ?? context.Connection.RemoteIpAddress?.ToString()
        ?? "unknown";
}

public partial class Program;
