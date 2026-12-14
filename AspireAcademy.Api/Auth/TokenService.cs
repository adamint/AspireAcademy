using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AspireAcademy.Api.Data;
using Microsoft.IdentityModel.Tokens;

namespace AspireAcademy.Api.Auth;

public sealed class TokenService(IConfiguration configuration, TimeProvider time)
{
    public const string Issuer = "learnaspire.dev";
    public const string GenerationClaim = "account_generation";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    readonly byte[] key = Encoding.UTF8.GetBytes(configuration["Jwt:Key"]
        ?? throw new InvalidOperationException("Missing Jwt:Key. The AppHost sets it."));

    public SymmetricSecurityKey SigningKey => new(key);

    public string IssueToken(UserDoc user)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var token = new JwtSecurityToken(
            issuer: Issuer,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id),
                new Claim("login", user.Login),
                new Claim(GenerationClaim, user.AccountGeneration?.ToString("N")
                    ?? throw new InvalidOperationException("The account has no generation.")),
            ],
            notBefore: now,
            expires: now + Lifetime,
            signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    // OAuth state is signed instead of stored, so it survives the API scaling to zero mid sign-in.
    public string CreateState(string returnTo)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new OAuthState(returnTo, time.GetUtcNow().AddMinutes(10).ToUnixTimeSeconds(), Guid.NewGuid().ToString("N")));
        return $"{Base64UrlEncoder.Encode(payload)}.{Base64UrlEncoder.Encode(Sign(payload))}";
    }

    public string? ReadState(string? state)
    {
        var parts = state?.Split('.');
        if (parts is not { Length: 2 })
        {
            return null;
        }
        try
        {
            var payload = Base64UrlEncoder.DecodeBytes(parts[0]);
            if (!CryptographicOperations.FixedTimeEquals(Sign(payload), Base64UrlEncoder.DecodeBytes(parts[1])))
            {
                return null;
            }
            var parsed = JsonSerializer.Deserialize<OAuthState>(payload);
            return parsed is not null && parsed.Expires > time.GetUtcNow().ToUnixTimeSeconds() ? parsed.ReturnTo : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    byte[] Sign(byte[] payload) => HMACSHA256.HashData(key, (byte[])[.. "oauth-state:"u8, .. payload]);

    sealed record OAuthState(string ReturnTo, long Expires, string Nonce);
}
