using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Qartuli_Dasi.Data;

namespace Qartuli_Dasi.Auth;

public class JwtOptions
{
    public string Secret { get; set; } = "";
    public string Issuer { get; set; } = "kartuli-dasi-api";
    public string Audience { get; set; } = "kartuli-dasi-admin";
    public int LifetimeMinutes { get; set; } = 120;

    public SymmetricSecurityKey Key => new(Encoding.UTF8.GetBytes(Secret));
}

/// <summary>Claim names inside the token (kept short and unmapped).</summary>
public static class ClaimNames
{
    public const string Id = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string Stamp = "stamp";
}

public class TokenService(JwtOptions options)
{
    private readonly JsonWebTokenHandler _handler = new();

    public (string Token, DateTimeOffset ExpiresAt) Issue(AdminUser user)
    {
        var expires = DateTimeOffset.UtcNow.AddMinutes(options.LifetimeMinutes);
        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            NotBefore = DateTime.UtcNow,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(options.Key, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [ClaimNames.Id] = user.Id.ToString(),
                [ClaimNames.Email] = user.Email,
                [ClaimNames.Name] = user.DisplayName,
                [ClaimNames.Role] = user.Role,
                [ClaimNames.Stamp] = user.SecurityStamp,
                ["jti"] = Guid.NewGuid().ToString("N"),
            },
        });
        return (token, expires);
    }
}

public static class UserExtensions
{
    public static int? UserId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(ClaimNames.Id), out var id) ? id : null;

    public static string UserEmail(this ClaimsPrincipal user) => user.FindFirstValue(ClaimNames.Email) ?? "";
}
