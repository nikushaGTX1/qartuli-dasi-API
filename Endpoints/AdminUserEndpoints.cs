using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Qartuli_Dasi.Auth;
using Qartuli_Dasi.Data;
using Qartuli_Dasi.Services;

namespace Qartuli_Dasi.Endpoints;

/// <summary>Admin accounts and the audit log — super-admins only.</summary>
public static class AdminUserEndpoints
{
    public static void MapAdminUserEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin").WithTags("Admin users").RequireAuthorization(Policies.SuperAdmin);

        g.MapGet("/users", async (AppDbContext db) =>
            (await db.AdminUsers.AsNoTracking().OrderBy(u => u.Email).ToListAsync()).Select(UserDto.From));
        g.MapPost("/users", Create);
        g.MapPut("/users/{id:int}", Update);
        g.MapPost("/users/{id:int}/password", ResetPassword);
        g.MapPost("/users/{id:int}/unlock", Unlock);
        g.MapDelete("/users/{id:int}", Remove);

        g.MapGet("/audit", async (AppDbContext db, int take = 200) =>
            await db.AuditLog.AsNoTracking().OrderByDescending(a => a.At).Take(Math.Clamp(take, 1, 1000)).ToListAsync());
    }

    private static async Task<IResult> Create(CreateUserRequest req, AppDbContext db, Audit audit)
    {
        var email = req.Email?.Trim().ToLowerInvariant();
        var v = new Validator()
            .Email("email", email)
            .Required("displayName", req.DisplayName, 100)
            .OneOf("role", req.Role, [Roles.SuperAdmin, Roles.Editor]);
        if (PasswordRules.Check(req.Password) is { } problem) v.Add("password", $"Password: {problem}.");
        if (email is not null && await db.AdminUsers.AnyAsync(u => u.Email == email)) v.Add("email", "This email is already used.");
        if (!v.IsValid) return v.Problem();

        var user = new AdminUser { Email = email!, DisplayName = req.DisplayName!.Trim(), Role = req.Role! };
        user.PasswordHash = new PasswordHasher<AdminUser>().HashPassword(user, req.Password!);
        db.AdminUsers.Add(user);
        await db.SaveChangesAsync();
        audit.Log("create", "user", user.Id, $"{user.Email} ({user.Role})");
        await db.SaveChangesAsync();
        return Results.Created($"/api/admin/users/{user.Id}", UserDto.From(user));
    }

    private static async Task<IResult> Update(int id, UpdateUserRequest req, HttpContext http, AppDbContext db, Audit audit)
    {
        var user = await db.AdminUsers.FindAsync(id);
        if (user is null) return Results.NotFound();

        var v = new Validator()
            .Required("displayName", req.DisplayName, 100)
            .OneOf("role", req.Role, [Roles.SuperAdmin, Roles.Editor]);
        var isSelf = http.User.UserId() == id;
        if (isSelf && (!req.IsActive || req.Role != Roles.SuperAdmin))
            v.Add("role", "You can't demote or deactivate your own account.");
        if (!v.IsValid) return v.Problem();

        var losesSuperAdmin = user.Role == Roles.SuperAdmin && user.IsActive && (req.Role != Roles.SuperAdmin || !req.IsActive);
        if (losesSuperAdmin && !await OtherActiveSuperAdminExists(db, id))
            return new Validator().Add("role", "At least one active super-admin must remain.").Problem();

        var securityChanged = user.Role != req.Role || user.IsActive != req.IsActive;
        user.DisplayName = req.DisplayName!.Trim();
        user.Role = req.Role!;
        user.IsActive = req.IsActive;
        if (securityChanged) user.SecurityStamp = Guid.NewGuid().ToString("N"); // signs the user out everywhere

        audit.Log("update", "user", id, $"{user.Email}: role={user.Role}, active={user.IsActive}");
        await db.SaveChangesAsync();
        return Results.Ok(UserDto.From(user));
    }

    private static async Task<IResult> ResetPassword(int id, ResetPasswordRequest req, AppDbContext db, Audit audit)
    {
        var user = await db.AdminUsers.FindAsync(id);
        if (user is null) return Results.NotFound();
        if (PasswordRules.Check(req.Password) is { } problem)
            return new Validator().Add("password", $"Password: {problem}.").Problem();

        user.PasswordHash = new PasswordHasher<AdminUser>().HashPassword(user, req.Password!);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        audit.Log("reset-password", "user", id, user.Email);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Unlock(int id, AppDbContext db, Audit audit)
    {
        var user = await db.AdminUsers.FindAsync(id);
        if (user is null) return Results.NotFound();
        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        audit.Log("unlock", "user", id, user.Email);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Remove(int id, HttpContext http, AppDbContext db, Audit audit)
    {
        if (http.User.UserId() == id)
            return new Validator().Add("id", "You can't delete your own account.").Problem();
        var user = await db.AdminUsers.FindAsync(id);
        if (user is null) return Results.NotFound();
        if (user.Role == Roles.SuperAdmin && user.IsActive && !await OtherActiveSuperAdminExists(db, id))
            return new Validator().Add("id", "At least one active super-admin must remain.").Problem();

        db.AdminUsers.Remove(user);
        audit.Log("delete", "user", id, user.Email);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static Task<bool> OtherActiveSuperAdminExists(AppDbContext db, int exceptId) =>
        db.AdminUsers.AnyAsync(u => u.Id != exceptId && u.Role == Roles.SuperAdmin && u.IsActive);
}
