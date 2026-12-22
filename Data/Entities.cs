namespace Qartuli_Dasi.Data;

/// <summary>Text in the site's three languages. Stored as three columns on the owning table.</summary>
public class LocalizedText
{
    public string Ka { get; set; } = "";
    public string En { get; set; } = "";
    public string Ru { get; set; } = "";
}

public static class Roles
{
    /// <summary>Manages everything, including admin accounts and the audit log.</summary>
    public const string SuperAdmin = "SuperAdmin";
    /// <summary>Manages site content only.</summary>
    public const string Editor = "Editor";

    public static bool IsValid(string role) => role is SuperAdmin or Editor;
}

public class AdminUser
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = Roles.Editor;
    public bool IsActive { get; set; } = true;
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    /// <summary>Changes whenever the password, role or status changes, which invalidates every issued token.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAt { get; set; }
}

public static class NewsCategories
{
    public static readonly string[] All = ["statement", "meeting", "regions", "video"];
}

public class NewsArticle
{
    public int Id { get; set; }
    public string Category { get; set; } = "statement";
    public DateOnly PublishedOn { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public bool IsPublished { get; set; }
    public string? CoverImageUrl { get; set; }
    public LocalizedText Title { get; set; } = new();
    public LocalizedText Summary { get; set; } = new();
    /// <summary>Article text; paragraphs are separated by blank lines.</summary>
    public LocalizedText Body { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class VideoKinds
{
    public static readonly string[] All = ["interview", "debate", "speech", "report"];
}

public class Video
{
    public int Id { get; set; }
    public string Kind { get; set; } = "interview";
    public string YoutubeUrl { get; set; } = "";
    public LocalizedText Title { get; set; } = new();
    public LocalizedText Show { get; set; } = new();
    public LocalizedText Channel { get; set; } = new();
    public DateOnly? AiredOn { get; set; }
    public bool IsPublished { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Photo
{
    public int Id { get; set; }
    public string ImageUrl { get; set; } = "";
    public string? ThumbUrl { get; set; }
    public LocalizedText Caption { get; set; } = new();
    public DateOnly? TakenOn { get; set; }
    public bool IsPublished { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class TeamMember
{
    public int Id { get; set; }
    public LocalizedText Name { get; set; } = new();
    public LocalizedText Position { get; set; } = new();
    public LocalizedText Bio { get; set; } = new();
    public string? PhotoUrl { get; set; }
    /// <summary>The party chairman is shown on the home page and at the top of the Team page.</summary>
    public bool IsChairman { get; set; }
    public bool IsPublished { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class RegionOffice
{
    public int Id { get; set; }
    public LocalizedText Name { get; set; } = new();
    public LocalizedText Center { get; set; } = new();
    public LocalizedText Address { get; set; } = new();
    public string Phone { get; set; } = "";
    public int SortOrder { get; set; }
}

/// <summary>
/// Overrides one of the site's built-in texts (for example "hero.title").
/// A null language keeps the built-in text for that language.
/// </summary>
public class SiteText
{
    public string Key { get; set; } = "";
    public string? Ka { get; set; }
    public string? En { get; set; }
    public string? Ru { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class SiteSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public static class SubmissionTypes
{
    public const string Join = "join";
    public const string Contact = "contact";
    public const string Newsletter = "newsletter";
}

/// <summary>Membership applications, contact messages and newsletter sign-ups sent from the site.</summary>
public class Submission
{
    public int Id { get; set; }
    public string Type { get; set; } = SubmissionTypes.Contact;
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Region { get; set; }
    public string? Subject { get; set; }
    public string? Message { get; set; }
    public string? Language { get; set; }
    public bool IsRead { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class AuditEntry
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    public string UserEmail { get; set; } = "";
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public string? Ip { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}
