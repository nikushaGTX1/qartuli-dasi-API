using System.Globalization;
using Microsoft.AspNetCore.Http.Features;

namespace Qartuli_Dasi.Services;

public class VideoUploadException(string message) : Exception(message);

/// <summary>
/// Stores an uploaded video as it is (no conversion). The type is decided by the file's
/// first bytes, never by the name or type the browser sent.
/// </summary>
public class VideoUploader(IFileStore store)
{
    public const long MaxBytes = 300L * 1024 * 1024;
    /// <summary>Space always kept free, so that videos can't use up the room needed for photos.</summary>
    private const long ReservedBytes = 200L * 1024 * 1024;

    private const string TooLarge = "The video is larger than 300 MB.";

    public async Task<string> SaveAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength is not { } length) throw new VideoUploadException("The file size is missing.");
        if (length == 0) throw new VideoUploadException("The file is empty.");
        if (length > MaxBytes) throw new VideoUploadException(TooLarge);
        if (store.FreeSpace() is { } free && free < length + ReservedBytes)
            throw new VideoUploadException("There is not enough storage space. Delete old videos or use a YouTube link.");

        // Kestrel's default limit is 30 MB.
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxBytes;

        // Received into a temporary file first: an interrupted upload never reaches the public folder.
        await using var temp = new FileStream(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.upload"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);

        var head = new byte[12];
        var read = await request.Body.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
        var (ext, type) = Detect(head.AsSpan(0, read));
        await temp.WriteAsync(head.AsMemory(0, read), ct);
        await request.Body.CopyToAsync(temp, ct);
        temp.Position = 0;

        // Invariant: in some languages "/" in a date format is replaced by another separator.
        var month = DateTime.UtcNow.ToString("yyyy/MM", CultureInfo.InvariantCulture);
        return await store.SaveAsync($"uploads/videos/{month}/{Guid.NewGuid():N}.{ext}", temp, type, ct);
    }

    private static (string Ext, string Type) Detect(ReadOnlySpan<byte> head)
    {
        // MP4 and iPhone MOV share one container; browsers play both as video/mp4.
        if (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8)) return ("mp4", "video/mp4");
        if (head.Length >= 4 && head[..4].SequenceEqual<byte>([0x1A, 0x45, 0xDF, 0xA3])) return ("webm", "video/webm");
        throw new VideoUploadException("Only MP4, MOV or WebM videos are allowed.");
    }
}
