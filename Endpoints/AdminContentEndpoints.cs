using Microsoft.EntityFrameworkCore;
using Qartuli_Dasi.Data;
using Qartuli_Dasi.Services;

namespace Qartuli_Dasi.Endpoints;

/// <summary>Content management — any signed-in admin (Editor or SuperAdmin).</summary>
public static class AdminContentEndpoints
{
    public static void MapAdminContentEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization(Policies.Editor);

        g.MapGet("/dashboard", Dashboard);

        // news
        g.MapGet("/news", async (AppDbContext db) =>
            await db.News.AsNoTracking().OrderByDescending(n => n.PublishedOn).ThenByDescending(n => n.Id).ToListAsync());
        g.MapGet("/news/{id:int}", async (int id, AppDbContext db) =>
            await db.News.FindAsync(id) is { } n ? Results.Ok(n) : Results.NotFound());
        g.MapPost("/news", (NewsInput i, AppDbContext db, Audit a) => SaveNews(null, i, db, a));
        g.MapPut("/news/{id:int}", (int id, NewsInput i, AppDbContext db, Audit a) => SaveNews(id, i, db, a));
        g.MapDelete("/news/{id:int}", (int id, AppDbContext db, Audit a) => Delete(db.News, id, "news", db, a));

        // videos
        g.MapGet("/videos", async (AppDbContext db) =>
            await db.Videos.AsNoTracking().OrderBy(v => v.SortOrder).ThenByDescending(v => v.AiredOn).ThenByDescending(v => v.Id).ToListAsync());
        g.MapPost("/videos", (VideoInput i, AppDbContext db, Audit a, IFileStore f, ILogger<VideoUploader> l) => SaveVideo(null, i, db, a, f, l));
        g.MapPut("/videos/{id:int}", (int id, VideoInput i, AppDbContext db, Audit a, IFileStore f, ILogger<VideoUploader> l) => SaveVideo(id, i, db, a, f, l));
        g.MapDelete("/videos/{id:int}", DeleteVideo);

        // photos
        g.MapGet("/photos", async (AppDbContext db) =>
            await db.Photos.AsNoTracking().OrderBy(p => p.SortOrder).ThenByDescending(p => p.Id).ToListAsync());
        g.MapPost("/photos", (PhotoInput i, AppDbContext db, Audit a) => SavePhoto(null, i, db, a));
        g.MapPut("/photos/{id:int}", (int id, PhotoInput i, AppDbContext db, Audit a) => SavePhoto(id, i, db, a));
        g.MapDelete("/photos/{id:int}", (int id, AppDbContext db, Audit a) => Delete(db.Photos, id, "photo", db, a));

        // team / politicians
        g.MapGet("/team", async (AppDbContext db) =>
            await db.TeamMembers.AsNoTracking().OrderByDescending(t => t.IsChairman).ThenBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync());
        g.MapPost("/team", (TeamInput i, AppDbContext db, Audit a) => SaveTeam(null, i, db, a));
        g.MapPut("/team/{id:int}", (int id, TeamInput i, AppDbContext db, Audit a) => SaveTeam(id, i, db, a));
        g.MapDelete("/team/{id:int}", (int id, AppDbContext db, Audit a) => Delete(db.TeamMembers, id, "team", db, a));

        // regional offices
        g.MapGet("/regions", async (AppDbContext db) =>
            await db.Regions.AsNoTracking().OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToListAsync());
        g.MapPost("/regions", (RegionInput i, AppDbContext db, Audit a) => SaveRegion(null, i, db, a));
        g.MapPut("/regions/{id:int}", (int id, RegionInput i, AppDbContext db, Audit a) => SaveRegion(id, i, db, a));
        g.MapDelete("/regions/{id:int}", (int id, AppDbContext db, Audit a) => Delete(db.Regions, id, "region", db, a));

        // site texts (overrides of the built-in texts)
        g.MapGet("/texts", async (AppDbContext db) => await db.SiteTexts.AsNoTracking().OrderBy(t => t.Key).ToListAsync());
        g.MapPut("/texts/{key}", SaveText);
        g.MapDelete("/texts/{key}", async (string key, AppDbContext db, Audit a) =>
        {
            var t = await db.SiteTexts.FindAsync(key);
            if (t is null) return Results.NoContent();
            db.SiteTexts.Remove(t);
            a.Log("reset", "text", key);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // settings: phone, email, social links…
        g.MapGet("/settings", async (AppDbContext db) => await db.SiteSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value));
        g.MapPut("/settings", SaveSettings);

        // uploads
        g.MapPost("/uploads", Upload).DisableAntiforgery();
        g.MapPost("/uploads/video", UploadVideo);

        // inbox: membership applications, contact messages, newsletter
        g.MapGet("/submissions", async (AppDbContext db, string? type) =>
        {
            var q = db.Submissions.AsNoTracking();
            if (type is { Length: > 0 }) q = q.Where(s => s.Type == type);
            return await q.OrderByDescending(s => s.CreatedAt).Take(1000).ToListAsync();
        });
        g.MapPost("/submissions/{id:int}/read", async (int id, bool? read, AppDbContext db) =>
        {
            var s = await db.Submissions.FindAsync(id);
            if (s is null) return Results.NotFound();
            s.IsRead = read ?? true;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
        g.MapDelete("/submissions/{id:int}", (int id, AppDbContext db, Audit a) => Delete(db.Submissions, id, "submission", db, a));
    }

    private static async Task<IResult> Dashboard(AppDbContext db)
    {
        return Results.Ok(new
        {
            news = await db.News.CountAsync(),
            newsDrafts = await db.News.CountAsync(n => !n.IsPublished),
            videos = await db.Videos.CountAsync(),
            photos = await db.Photos.CountAsync(),
            team = await db.TeamMembers.CountAsync(),
            texts = await db.SiteTexts.CountAsync(),
            unreadJoin = await db.Submissions.CountAsync(s => s.Type == SubmissionTypes.Join && !s.IsRead),
            unreadContact = await db.Submissions.CountAsync(s => s.Type == SubmissionTypes.Contact && !s.IsRead),
            subscribers = await db.Submissions.CountAsync(s => s.Type == SubmissionTypes.Newsletter),
        });
    }

    // ---------- save helpers ----------

    private static async Task<IResult> SaveNews(int? id, NewsInput i, AppDbContext db, Audit audit)
    {
        var v = new Validator()
            .OneOf("category", i.Category, NewsCategories.All)
            .Url("coverImageUrl", i.CoverImageUrl)
            .Localized("title", i.Title, 300)
            .Localized("summary", i.Summary, 1000, required: false)
            .Localized("body", i.Body, 50_000, required: false);
        if (!v.IsValid) return v.Problem();

        var n = id is null ? new NewsArticle() : await db.News.FindAsync(id);
        if (n is null) return Results.NotFound();

        n.Category = i.Category!;
        n.PublishedOn = i.PublishedOn ?? DateOnly.FromDateTime(DateTime.UtcNow);
        n.IsPublished = i.IsPublished;
        n.CoverImageUrl = Text.Trimmed(i.CoverImageUrl);
        n.Title = Text.Clean(i.Title);
        n.Summary = Text.Clean(i.Summary);
        n.Body = Text.Clean(i.Body);
        n.UpdatedAt = DateTimeOffset.UtcNow;
        if (id is null) db.News.Add(n);

        await db.SaveChangesAsync();
        audit.Log(id is null ? "create" : "update", "news", n.Id, n.Title.Ka);
        await db.SaveChangesAsync();
        return id is null ? Results.Created($"/api/admin/news/{n.Id}", n) : Results.Ok(n);
    }

    private static async Task<IResult> SaveVideo(int? id, VideoInput i, AppDbContext db, Audit audit,
        IFileStore files, ILogger<VideoUploader> logger)
    {
        var v = new Validator()
            .OneOf("kind", i.Kind, VideoKinds.All)
            .Localized("title", i.Title, 300)
            .Localized("show", i.Show, 200, required: false)
            .Localized("channel", i.Channel, 100, required: false);
        if (!Text.IsYoutube(i.YoutubeUrl) && Text.UploadedVideoKey(i.YoutubeUrl) is null)
            v.Add("youtubeUrl", "Upload a video or paste a YouTube link (youtube.com or youtu.be).");
        if (!v.IsValid) return v.Problem();

        var x = id is null ? new Video() : await db.Videos.FindAsync(id);
        if (x is null) return Results.NotFound();

        var oldUrl = x.YoutubeUrl;
        x.Kind = i.Kind!;
        x.YoutubeUrl = i.YoutubeUrl!.Trim();
        x.Title = Text.Clean(i.Title);
        x.Show = Text.Clean(i.Show);
        x.Channel = Text.Clean(i.Channel);
        x.AiredOn = i.AiredOn;
        x.IsPublished = i.IsPublished;
        x.SortOrder = i.SortOrder;
        x.UpdatedAt = DateTimeOffset.UtcNow;
        if (id is null) db.Videos.Add(x);

        await db.SaveChangesAsync();
        audit.Log(id is null ? "create" : "update", "video", x.Id, x.Title.Ka);
        await db.SaveChangesAsync();
        if (oldUrl != x.YoutubeUrl) await RemoveVideoFile(oldUrl, db, files, logger);
        return id is null ? Results.Created($"/api/admin/videos/{x.Id}", x) : Results.Ok(x);
    }

    private static async Task<IResult> DeleteVideo(int id, AppDbContext db, Audit audit, IFileStore files, ILogger<VideoUploader> logger)
    {
        var url = await db.Videos.Where(v => v.Id == id).Select(v => v.YoutubeUrl).FirstOrDefaultAsync();
        var result = await Delete(db.Videos, id, "video", db, audit);
        await RemoveVideoFile(url, db, files, logger);
        return result;
    }

    /// <summary>Frees the space of an uploaded video that no record uses any more.</summary>
    private static async Task RemoveVideoFile(string? url, AppDbContext db, IFileStore files, ILogger logger)
    {
        if (Text.UploadedVideoKey(url) is not { } key || await db.Videos.AnyAsync(v => v.YoutubeUrl.EndsWith(key))) return;
        // The record is already saved: a file that can't be removed must not turn that into an error.
        try { await files.DeleteAsync(key, CancellationToken.None); }
        catch (Exception e) { logger.LogWarning(e, "Could not delete the video file {Key}.", key); }
    }

    private static async Task<IResult> SavePhoto(int? id, PhotoInput i, AppDbContext db, Audit audit)
    {
        var v = new Validator()
            .Url("imageUrl", i.ImageUrl, required: true)
            .Url("thumbUrl", i.ThumbUrl)
            .Localized("caption", i.Caption, 500, required: false);
        if (!v.IsValid) return v.Problem();

        var p = id is null ? new Photo() : await db.Photos.FindAsync(id);
        if (p is null) return Results.NotFound();

        p.ImageUrl = i.ImageUrl!.Trim();
        p.ThumbUrl = Text.Trimmed(i.ThumbUrl);
        p.Caption = Text.Clean(i.Caption);
        p.TakenOn = i.TakenOn;
        p.IsPublished = i.IsPublished;
        p.SortOrder = i.SortOrder;
        if (id is null) db.Photos.Add(p);

        await db.SaveChangesAsync();
        audit.Log(id is null ? "create" : "update", "photo", p.Id, p.Caption.Ka);
        await db.SaveChangesAsync();
        return id is null ? Results.Created($"/api/admin/photos/{p.Id}", p) : Results.Ok(p);
    }

    private static async Task<IResult> SaveTeam(int? id, TeamInput i, AppDbContext db, Audit audit)
    {
        var v = new Validator()
            .Localized("name", i.Name, 150)
            .Localized("position", i.Position, 200, required: false)
            .Localized("bio", i.Bio, 5000, required: false)
            .Url("photoUrl", i.PhotoUrl);
        if (!v.IsValid) return v.Problem();

        var t = id is null ? new TeamMember() : await db.TeamMembers.FindAsync(id);
        if (t is null) return Results.NotFound();

        // Only one chairman at a time.
        if (i.IsChairman)
            await db.TeamMembers.Where(m => m.IsChairman && m.Id != (id ?? 0))
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsChairman, false));

        t.Name = Text.Clean(i.Name);
        t.Position = Text.Clean(i.Position);
        t.Bio = Text.Clean(i.Bio);
        t.PhotoUrl = Text.Trimmed(i.PhotoUrl);
        t.IsChairman = i.IsChairman;
        t.IsPublished = i.IsPublished;
        t.SortOrder = i.SortOrder;
        t.UpdatedAt = DateTimeOffset.UtcNow;
        if (id is null) db.TeamMembers.Add(t);

        await db.SaveChangesAsync();
        audit.Log(id is null ? "create" : "update", "team", t.Id, t.Name.Ka);
        await db.SaveChangesAsync();
        return id is null ? Results.Created($"/api/admin/team/{t.Id}", t) : Results.Ok(t);
    }

    private static async Task<IResult> SaveRegion(int? id, RegionInput i, AppDbContext db, Audit audit)
    {
        var v = new Validator()
            .Localized("name", i.Name, 150)
            .Localized("center", i.Center, 150, required: false)
            .Localized("address", i.Address, 300, required: false)
            .Optional("phone", i.Phone, 50);
        if (!v.IsValid) return v.Problem();

        var r = id is null ? new RegionOffice() : await db.Regions.FindAsync(id);
        if (r is null) return Results.NotFound();

        r.Name = Text.Clean(i.Name);
        r.Center = Text.Clean(i.Center);
        r.Address = Text.Clean(i.Address);
        r.Phone = i.Phone?.Trim() ?? "";
        r.SortOrder = i.SortOrder;
        if (id is null) db.Regions.Add(r);

        await db.SaveChangesAsync();
        audit.Log(id is null ? "create" : "update", "region", r.Id, r.Name.Ka);
        await db.SaveChangesAsync();
        return id is null ? Results.Created($"/api/admin/regions/{r.Id}", r) : Results.Ok(r);
    }

    private static async Task<IResult> SaveText(string key, TextInput i, AppDbContext db, Audit audit)
    {
        if (!Text.TextKey().IsMatch(key)) return Results.BadRequest();
        var v = new Validator().Optional("ka", i.Ka, 10_000).Optional("en", i.En, 10_000).Optional("ru", i.Ru, 10_000);
        if (!v.IsValid) return v.Problem();

        var ka = Text.Trimmed(i.Ka);
        var en = Text.Trimmed(i.En);
        var ru = Text.Trimmed(i.Ru);

        var t = await db.SiteTexts.FindAsync(key);
        if (ka is null && en is null && ru is null)
        {
            if (t is not null) db.SiteTexts.Remove(t);
        }
        else
        {
            if (t is null) db.SiteTexts.Add(t = new SiteText { Key = key });
            t.Ka = ka;
            t.En = en;
            t.Ru = ru;
            t.UpdatedAt = DateTimeOffset.UtcNow;
        }
        audit.Log("update", "text", key, ka);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> SaveSettings(Dictionary<string, string?> input, AppDbContext db, Audit audit)
    {
        var v = new Validator();
        foreach (var (key, value) in input)
        {
            if (!Seeder.DefaultSettings.ContainsKey(key)) { v.Add(key, "Unknown setting."); continue; }
            v.Optional(key, value, 1000);
            if (key is "facebook" or "instagram" or "youtube" or "tiktok") v.Url(key, value);
            if (key == "email") v.Email(key, value?.Trim(), required: false);
        }
        if (!v.IsValid) return v.Problem();

        foreach (var (key, value) in input)
        {
            var s = await db.SiteSettings.FindAsync(key);
            if (s is null) db.SiteSettings.Add(s = new SiteSetting { Key = key });
            s.Value = value?.Trim() ?? "";
        }
        audit.Log("update", "settings", null, string.Join(", ", input.Keys));
        await db.SaveChangesAsync();
        return Results.Ok(await db.SiteSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value));
    }

    private static async Task<IResult> Upload(IFormFile? file, ImageProcessor images, Audit audit, AppDbContext db, CancellationToken ct)
    {
        if (file is null) return new Validator().Add("file", "Choose an image.").Problem();
        try
        {
            var result = await images.ProcessAsync(file, ct);
            audit.Log("upload", "image", null, result.Url);
            await db.SaveChangesAsync(ct);
            return Results.Ok(result);
        }
        catch (ImageUploadException e)
        {
            return new Validator().Add("file", e.Message).Problem();
        }
    }

    /// <summary>The request body is the video file itself (not a form), so large files are never held in memory.</summary>
    private static async Task<IResult> UploadVideo(HttpRequest request, VideoUploader videos, Audit audit, AppDbContext db, CancellationToken ct)
    {
        try
        {
            var url = await videos.SaveAsync(request, ct);
            audit.Log("upload", "video", null, url);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { url });
        }
        catch (VideoUploadException e)
        {
            return new Validator().Add("file", e.Message).Problem();
        }
    }

    private static async Task<IResult> Delete<T>(DbSet<T> set, int id, string entity, AppDbContext db, Audit audit) where T : class
    {
        var item = await set.FindAsync(id);
        if (item is null) return Results.NotFound();
        set.Remove(item);
        audit.Log("delete", entity, id);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }
}
