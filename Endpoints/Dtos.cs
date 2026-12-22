using Qartuli_Dasi.Data;

namespace Qartuli_Dasi.Endpoints;

// ---------- auth ----------
public record LoginRequest(string? Email, string? Password);
public record LoginResponse(string Token, DateTimeOffset ExpiresAt, UserDto User);
public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
public record UserDto(int Id, string Email, string DisplayName, string Role, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt, bool IsLockedOut)
{
    public static UserDto From(AdminUser u) =>
        new(u.Id, u.Email, u.DisplayName, u.Role, u.IsActive, u.CreatedAt, u.LastLoginAt, u.LockoutEnd > DateTimeOffset.UtcNow);
}

// ---------- users (super-admin) ----------
public record CreateUserRequest(string? Email, string? DisplayName, string? Role, string? Password);
public record UpdateUserRequest(string? DisplayName, string? Role, bool IsActive);
public record ResetPasswordRequest(string? Password);

// ---------- content ----------
public record NewsInput(string? Category, DateOnly? PublishedOn, bool IsPublished, string? CoverImageUrl,
    LocalizedText? Title, LocalizedText? Summary, LocalizedText? Body);

public record VideoInput(string? Kind, string? YoutubeUrl, LocalizedText? Title, LocalizedText? Show,
    LocalizedText? Channel, DateOnly? AiredOn, bool IsPublished, int SortOrder);

public record PhotoInput(string? ImageUrl, string? ThumbUrl, LocalizedText? Caption, DateOnly? TakenOn, bool IsPublished, int SortOrder);

public record TeamInput(LocalizedText? Name, LocalizedText? Position, LocalizedText? Bio, string? PhotoUrl,
    bool IsChairman, bool IsPublished, int SortOrder);

public record RegionInput(LocalizedText? Name, LocalizedText? Center, LocalizedText? Address, string? Phone, int SortOrder);

public record TextInput(string? Ka, string? En, string? Ru);

public record ReorderRequest(int[] Ids);

// ---------- public forms ----------
public record JoinForm(string? FirstName, string? LastName, string? Phone, string? Region, bool Consent, string? Language, string? Website);
public record ContactForm(string? Name, string? Email, string? Subject, string? Message, string? Language, string? Website);
public record NewsletterForm(string? Email, string? Language, string? Website);

public record Paged<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
