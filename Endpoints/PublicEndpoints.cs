using Microsoft.EntityFrameworkCore;
using Qartuli_Dasi.Data;

namespace Qartuli_Dasi.Endpoints;

/// <summary>Read-only content for the public website, plus its three forms.</summary>
public static class PublicEndpoints
{
    public static void MapPublicEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/public").WithTags("Public").AllowAnonymous();

        g.MapGet("/site", Site);
        g.MapGet("/news", NewsList);
        g.MapGet("/news/{id:int}", NewsItem);
        g.MapGet("/videos", Videos);
        g.MapGet("/photos", Photos);

        var forms = g.MapGroup("").RequireRateLimiting("forms");
        forms.MapPost("/join", Join);
        forms.MapPost("/contact", Contact);
        forms.MapPost("/newsletter", Newsletter);
    }

    private static void ShortCache(HttpContext http) =>
        http.Response.Headers.CacheControl = "public, max-age=30";

    /// <summary>Everything the site needs on start: settings, text overrides, team and regions.</summary>
    private static async Task<IResult> Site(AppDbContext db, HttpContext http)
    {
        var settings = await db.SiteSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value);
        var texts = await db.SiteTexts.AsNoTracking()
            .ToDictionaryAsync(t => t.Key, t => new { ka = t.Ka, en = t.En, ru = t.Ru });
        var team = await db.TeamMembers.AsNoTracking().Where(t => t.IsPublished)
            .OrderByDescending(t => t.IsChairman).ThenBy(t => t.SortOrder).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.Name, t.Position, t.Bio, t.PhotoUrl, t.IsChairman })
            .ToListAsync();
        var regions = await db.Regions.AsNoTracking().OrderBy(r => r.SortOrder).ThenBy(r => r.Id)
            .Select(r => new { r.Id, r.Name, r.Center, r.Address, r.Phone })
            .ToListAsync();

        ShortCache(http);
        return Results.Ok(new { settings, texts, team, regions });
    }

    private static async Task<IResult> NewsList(AppDbContext db, HttpContext http, string? category, int page = 1, int pageSize = 6)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);

        var q = db.News.AsNoTracking().Where(n => n.IsPublished);
        if (category is { Length: > 0 } && NewsCategories.All.Contains(category))
            q = q.Where(n => n.Category == category);

        var total = await q.CountAsync();
        var items = await q.OrderByDescending(n => n.PublishedOn).ThenByDescending(n => n.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(n => new { n.Id, n.Category, n.PublishedOn, n.CoverImageUrl, n.Title, n.Summary })
            .ToListAsync();

        ShortCache(http);
        return Results.Ok(new { items, total, page, pageSize });
    }

    private static async Task<IResult> NewsItem(int id, AppDbContext db, HttpContext http)
    {
        var n = await db.News.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.IsPublished);
        if (n is null) return Results.NotFound();
        ShortCache(http);
        return Results.Ok(new { n.Id, n.Category, n.PublishedOn, n.CoverImageUrl, n.Title, n.Summary, n.Body });
    }

    private static async Task<IResult> Videos(AppDbContext db, HttpContext http)
    {
        var items = await db.Videos.AsNoTracking().Where(v => v.IsPublished)
            .OrderBy(v => v.SortOrder).ThenByDescending(v => v.AiredOn).ThenByDescending(v => v.Id)
            .Select(v => new { v.Id, v.Kind, v.YoutubeUrl, v.Title, v.Show, v.Channel, v.AiredOn })
            .ToListAsync();
        ShortCache(http);
        return Results.Ok(items);
    }

    private static async Task<IResult> Photos(AppDbContext db, HttpContext http)
    {
        var items = await db.Photos.AsNoTracking().Where(p => p.IsPublished)
            .OrderBy(p => p.SortOrder).ThenByDescending(p => p.TakenOn).ThenByDescending(p => p.Id)
            .Select(p => new { p.Id, p.ImageUrl, p.ThumbUrl, p.Caption, p.TakenOn })
            .ToListAsync();
        ShortCache(http);
        return Results.Ok(items);
    }

    // ---------- forms ----------
    // "Website" is a hidden honeypot field: real visitors leave it empty, bots fill it in.

    private static async Task<IResult> Join(JoinForm f, AppDbContext db)
    {
        if (!string.IsNullOrEmpty(f.Website)) return Results.Accepted();
        var v = new Validator()
            .Required("firstName", f.FirstName, 50)
            .Required("lastName", f.LastName, 50)
            .Required("phone", f.Phone, 20)
            .Required("region", f.Region, 100);
        if (f.Phone is { Length: > 0 } && !System.Text.RegularExpressions.Regex.IsMatch(f.Phone, @"^\+?[0-9\s-]{9,20}$"))
            v.Add("phone", "Not a valid phone number.");
        if (!f.Consent) v.Add("consent", "Consent is required.");
        if (!v.IsValid) return v.Problem();

        db.Submissions.Add(new Submission
        {
            Type = SubmissionTypes.Join,
            FirstName = f.FirstName!.Trim(), LastName = f.LastName!.Trim(),
            Phone = f.Phone!.Trim(), Region = f.Region!.Trim(), Language = Lang(f.Language),
        });
        await db.SaveChangesAsync();
        return Results.Accepted();
    }

    private static async Task<IResult> Contact(ContactForm f, AppDbContext db)
    {
        if (!string.IsNullOrEmpty(f.Website)) return Results.Accepted();
        var v = new Validator()
            .Required("name", f.Name, 100)
            .Email("email", f.Email?.Trim())
            .Optional("subject", f.Subject, 200)
            .Required("message", f.Message, 5000);
        if (f.Message is { Length: > 0 and < 10 }) v.Add("message", "The message is too short.");
        if (!v.IsValid) return v.Problem();

        db.Submissions.Add(new Submission
        {
            Type = SubmissionTypes.Contact,
            FirstName = f.Name!.Trim(), Email = f.Email!.Trim(),
            Subject = Text.Trimmed(f.Subject), Message = f.Message!.Trim(), Language = Lang(f.Language),
        });
        await db.SaveChangesAsync();
        return Results.Accepted();
    }

    private static async Task<IResult> Newsletter(NewsletterForm f, AppDbContext db)
    {
        if (!string.IsNullOrEmpty(f.Website)) return Results.Accepted();
        var email = f.Email?.Trim().ToLowerInvariant();
        var v = new Validator().Email("email", email);
        if (!v.IsValid) return v.Problem();

        var exists = await db.Submissions.AnyAsync(s => s.Type == SubmissionTypes.Newsletter && s.Email == email);
        if (!exists)
        {
            db.Submissions.Add(new Submission { Type = SubmissionTypes.Newsletter, Email = email, Language = Lang(f.Language) });
            await db.SaveChangesAsync();
        }
        return Results.Accepted();
    }

    private static string Lang(string? l) => l is "en" or "ru" ? l : "ka";
}
