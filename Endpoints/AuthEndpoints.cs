using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Qartuli_Dasi.Auth;
using Qartuli_Dasi.Data;
using Qartuli_Dasi.Services;

namespace Qartuli_Dasi.Endpoints;

public static class AuthEndpoints
{
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    // Used to spend the same hashing time when the email doesn't exist (no account enumeration by timing).
    private static readonly string DummyHash = new PasswordHasher<AdminUser>().HashPassword(new AdminUser(), "dummy-password-123");

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Auth");

        g.MapPost("/login", Login).RequireRateLimiting("login").AllowAnonymous();
        g.MapGet("/me", Me).RequireAuthorization(Policies.Editor);
        g.MapPost("/change-password", ChangePassword).RequireAuthorization(Policies.Editor);
    }

    private static async Task<IResult> Login(LoginRequest req, AppDbContext db, TokenService tokens, HttpContext http)
    {
        const string invalid = "Invalid email or password.";
        var email = req.Email?.Trim().ToLowerInvariant() ?? "";
        var hasher = new PasswordHasher<AdminUser>();

        if (email.Length is 0 or > 200 || string.IsNullOrEmpty(req.Password) || req.Password.Length > 128)
            return Results.Problem(invalid, statusCode: 401);

        var user = await db.AdminUsers.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null)
        {
            hasher.VerifyHashedPassword(new AdminUser(), DummyHash, req.Password);
            return Results.Problem(invalid, statusCode: 401);
        }

        var now = DateTimeOffset.UtcNow;
        if (user.LockoutEnd > now)
        {
            var minutes = Math.Ceiling((user.LockoutEnd.Value - now).TotalMinutes);
            return Results.Problem($"Too many failed attempts. Try again in {minutes} minutes.", statusCode: 423);
        }

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password);
        if (result == PasswordVerificationResult.Failed || !user.IsActive)
        {
            var ip = http.Connection.RemoteIpAddress?.ToString();
            if (result == PasswordVerificationResult.Failed)
            {
                user.FailedLoginCount++;
                var locked = user.FailedLoginCount >= MaxFailedLogins;
                if (locked)
                {
                    user.LockoutEnd = now.Add(LockoutDuration);
                    user.FailedLoginCount = 0;
                }
                db.AuditLog.Add(new AuditEntry
                {
                    UserId = user.Id, UserEmail = user.Email, Action = locked ? "lockout" : "login-failed", Entity = "user",
                    EntityId = user.Id.ToString(), Ip = ip,
                    Details = locked ? $"Locked for {LockoutDuration.TotalMinutes:0} minutes after {MaxFailedLogins} wrong passwords" : "Wrong password",
                });
            }
            else
            {
                db.AuditLog.Add(new AuditEntry
                {
                    UserId = user.Id, UserEmail = user.Email, Action = "login-failed", Entity = "user",
                    EntityId = user.Id.ToString(), Ip = ip, Details = "Account is deactivated",
                });
            }
            await db.SaveChangesAsync();
            return Results.Problem(invalid, statusCode: 401);
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = hasher.HashPassword(user, req.Password);

        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        user.LastLoginAt = now;
        db.AuditLog.Add(new AuditEntry
        {
            UserId = user.Id, UserEmail = user.Email, Action = "login", Entity = "user",
            EntityId = user.Id.ToString(), Ip = http.Connection.RemoteIpAddress?.ToString(),
        });
        await db.SaveChangesAsync();

        var (token, expires) = tokens.Issue(user);
        return Results.Ok(new LoginResponse(token, expires, UserDto.From(user)));
    }

    private static async Task<IResult> Me(HttpContext http, AppDbContext db)
    {
        var user = await db.AdminUsers.FindAsync(http.User.UserId());
        return user is null ? Results.Unauthorized() : Results.Ok(UserDto.From(user));
    }

    private static async Task<IResult> ChangePassword(ChangePasswordRequest req, HttpContext http, AppDbContext db, TokenService tokens, Audit audit)
    {
        var user = await db.AdminUsers.FindAsync(http.User.UserId());
        if (user is null) return Results.Unauthorized();

        var hasher = new PasswordHasher<AdminUser>();
        var v = new Validator();
        if (string.IsNullOrEmpty(req.CurrentPassword) ||
            hasher.VerifyHashedPassword(user, user.PasswordHash, req.CurrentPassword) == PasswordVerificationResult.Failed)
            v.Add("currentPassword", "The current password is wrong.");
        if (PasswordRules.Check(req.NewPassword) is { } problem) v.Add("newPassword", $"Password: {problem}.");
        if (!v.IsValid) return v.Problem();

        user.PasswordHash = hasher.HashPassword(user, req.NewPassword!);
        user.SecurityStamp = Guid.NewGuid().ToString("N"); // signs out every other session
        audit.Log("change-password", "user", user.Id);
        await db.SaveChangesAsync();

        var (token, expires) = tokens.Issue(user);
        return Results.Ok(new LoginResponse(token, expires, UserDto.From(user)));
    }
}

public static class Policies
{
    /// <summary>Any active admin (Editor or SuperAdmin).</summary>
    public const string Editor = "editor";
    public const string SuperAdmin = "super-admin";
}
