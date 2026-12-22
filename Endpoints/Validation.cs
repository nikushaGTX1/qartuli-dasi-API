using System.Net.Mail;
using System.Text.RegularExpressions;
using Qartuli_Dasi.Data;

namespace Qartuli_Dasi.Endpoints;

/// <summary>Collects field errors and turns them into a 400 ValidationProblem.</summary>
public partial class Validator
{
    private readonly Dictionary<string, List<string>> _errors = new();

    public bool IsValid => _errors.Count == 0;

    public Validator Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var list)) _errors[field] = list = [];
        list.Add(message);
        return this;
    }

    public Validator Required(string field, string? value, int max = 500)
    {
        if (string.IsNullOrWhiteSpace(value)) Add(field, "Required.");
        else if (value.Length > max) Add(field, $"At most {max} characters.");
        return this;
    }

    public Validator Optional(string field, string? value, int max)
    {
        if (value is { Length: > 0 } && value.Length > max) Add(field, $"At most {max} characters.");
        return this;
    }

    /// <summary>Georgian text is required; English and Russian are optional (the site falls back to Georgian).</summary>
    public Validator Localized(string field, LocalizedText? text, int max, bool required = true)
    {
        if (required && string.IsNullOrWhiteSpace(text?.Ka)) Add($"{field}.ka", "Georgian text is required.");
        Optional($"{field}.ka", text?.Ka, max);
        Optional($"{field}.en", text?.En, max);
        Optional($"{field}.ru", text?.Ru, max);
        return this;
    }

    public Validator OneOf(string field, string? value, string[] allowed)
    {
        if (value is null || !allowed.Contains(value)) Add(field, $"Must be one of: {string.Join(", ", allowed)}.");
        return this;
    }

    public Validator Email(string field, string? value, bool required = true)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required) Add(field, "Required.");
            return this;
        }
        if (value.Length > 200 || !MailAddress.TryCreate(value, out var addr) || addr.Address != value.Trim())
            Add(field, "Not a valid email address.");
        return this;
    }

    /// <summary>Only http(s) links, or a site-relative path like images/chairman.jpg.</summary>
    public Validator Url(string field, string? value, bool required = false)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required) Add(field, "Required.");
            return this;
        }
        var ok = value.Length <= 500 &&
                 (Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri.Scheme is "https" or "http" : RelativePath().IsMatch(value));
        if (!ok) Add(field, "Not a valid link.");
        return this;
    }

    public IResult Problem() =>
        Results.ValidationProblem(_errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));

    [GeneratedRegex(@"^[a-zA-Z0-9/_\-.]+$")]
    private static partial Regex RelativePath();
}

public static partial class Text
{
    public static LocalizedText Clean(LocalizedText? t) => new()
    {
        Ka = t?.Ka?.Trim() ?? "",
        En = t?.En?.Trim() ?? "",
        Ru = t?.Ru?.Trim() ?? "",
    };

    public static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex(@"^[A-Za-z0-9_.]{1,200}$")]
    public static partial Regex TextKey();

    [GeneratedRegex(@"(?:youtu\.be/|v=|/embed/|/shorts/|/live/)([\w-]{11})")]
    private static partial Regex YoutubeLink();

    [GeneratedRegex(@"^[\w-]{11}$")]
    private static partial Regex YoutubeIdOnly();

    /// <summary>Address of a video uploaded through the admin panel; the group is its storage key.</summary>
    [GeneratedRegex(@"^https?://[^/?#]+/(uploads/videos/\d{4}/\d{2}/[0-9a-f]{32}\.(?:mp4|webm))\z")]
    private static partial Regex UploadedVideo();

    /// <summary>Storage key of an uploaded video, or null for anything else (e.g. a YouTube link).</summary>
    public static string? UploadedVideoKey(string? url) =>
        url is not null && UploadedVideo().Match(url.Trim()) is { Success: true } m ? m.Groups[1].Value : null;

    public static bool IsYoutube(string? value) =>
        value is { Length: > 0 } && (YoutubeIdOnly().IsMatch(value.Trim()) ||
            (Uri.TryCreate(value.Trim(), UriKind.Absolute, out var u) && u.Scheme == "https" &&
             (u.Host.EndsWith("youtube.com") || u.Host == "youtu.be") && YoutubeLink().IsMatch(value)));
}
