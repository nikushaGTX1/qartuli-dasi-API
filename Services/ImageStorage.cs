using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using SkiaSharp;

namespace Qartuli_Dasi.Services;

public interface IFileStore
{
    /// <summary>Saves the bytes under <paramref name="key"/> and returns the public URL.</summary>
    Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct);

    /// <summary>Removes a stored file; does nothing when it no longer exists.</summary>
    Task DeleteAsync(string key, CancellationToken ct);

    /// <summary>Free space in bytes, or null when storage has no fixed size.</summary>
    long? FreeSpace();
}

public class R2Options
{
    public string AccountId { get; set; } = "";
    public string AccessKeyId { get; set; } = "";
    public string SecretAccessKey { get; set; } = "";
    public string Bucket { get; set; } = "";
    /// <summary>Public base URL of the bucket, e.g. https://media.kartulidasi.ge or https://pub-xxxx.r2.dev</summary>
    public string PublicBaseUrl { get; set; } = "";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(AccountId) && !string.IsNullOrWhiteSpace(AccessKeyId) &&
        !string.IsNullOrWhiteSpace(SecretAccessKey) && !string.IsNullOrWhiteSpace(Bucket) &&
        !string.IsNullOrWhiteSpace(PublicBaseUrl);
}

/// <summary>Cloudflare R2 (S3-compatible) storage — used in production.</summary>
public class R2FileStore : IFileStore, IDisposable
{
    private readonly R2Options _options;
    private readonly AmazonS3Client _client;

    public R2FileStore(R2Options options)
    {
        _options = options;
        _client = new AmazonS3Client(
            new BasicAWSCredentials(options.AccessKeyId, options.SecretAccessKey),
            new AmazonS3Config
            {
                ServiceURL = $"https://{options.AccountId}.r2.cloudflarestorage.com",
                ForcePathStyle = true,
                AuthenticationRegion = "auto",
                // R2 does not support the newer default checksum headers.
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            });
    }

    public async Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        await _client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _options.Bucket,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            DisablePayloadSigning = true,
            Headers = { CacheControl = "public, max-age=31536000, immutable" },
        }, ct);
        return $"{_options.PublicBaseUrl.TrimEnd('/')}/{key}";
    }

    public Task DeleteAsync(string key, CancellationToken ct) => _client.DeleteObjectAsync(_options.Bucket, key, ct);

    public long? FreeSpace() => null;

    public void Dispose() => _client.Dispose();
}

/// <summary>Saves files in wwwroot/uploads when R2 isn't configured (on Railway a volume is mounted there).</summary>
public class LocalFileStore(IWebHostEnvironment env, IHttpContextAccessor http) : IFileStore
{
    public async Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var file = File.Create(path))
            await content.CopyToAsync(file, ct);

        var req = http.HttpContext!.Request;
        return $"{req.Scheme}://{req.Host}/{key}";
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        var path = PathOf(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    public long? FreeSpace()
    {
        var dir = PathOf("uploads");
        Directory.CreateDirectory(dir);
        return new DriveInfo(dir).AvailableFreeSpace;
    }

    private string PathOf(string key) => Path.Combine(
        env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), key.Replace('/', Path.DirectorySeparatorChar));
}

public record UploadedImage(string Url, string ThumbUrl, int Width, int Height);

public class ImageUploadException(string message) : Exception(message);

/// <summary>
/// Turns an uploaded file into safe web images: decodes it (so only real images pass),
/// fixes orientation, drops all metadata (GPS etc.), resizes and re-encodes as WebP.
/// Uses SkiaSharp (MIT); re-encoding from raw pixels never carries EXIF/XMP/IPTC over.
/// </summary>
public class ImageProcessor(IFileStore store)
{
    public const long MaxBytes = 10 * 1024 * 1024;
    private const int MaxSide = 2000;
    private const int ThumbSide = 640;
    private const long MaxPixels = 40_000_000; // refuses "decompression bombs"

    private static readonly string[] AllowedTypes = ["image/jpeg", "image/png", "image/webp", "image/gif"];
    private static readonly SKEncodedImageFormat[] AllowedFormats =
        [SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Png, SKEncodedImageFormat.Webp, SKEncodedImageFormat.Gif];

    public async Task<UploadedImage> ProcessAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length == 0) throw new ImageUploadException("The file is empty.");
        if (file.Length > MaxBytes) throw new ImageUploadException("The image is larger than 10 MB.");
        if (!AllowedTypes.Contains(file.ContentType, StringComparer.OrdinalIgnoreCase))
            throw new ImageUploadException("Only JPG, PNG, WebP or GIF images are allowed.");

        using var buffer = new MemoryStream((int)file.Length);
        await using (var input = file.OpenReadStream())
            await input.CopyToAsync(buffer, ct);
        buffer.Position = 0;

        using var original = Decode(buffer);
        if (original.Width < 50 || original.Height < 50) throw new ImageUploadException("The image is too small.");

        var baseKey = $"uploads/{DateTime.UtcNow:yyyy/MM}/{Guid.NewGuid():N}";

        using var large = Fit(original, MaxSide);
        var url = await SaveWebp(large, $"{baseKey}.webp", 82, ct);

        using var thumb = Fit(original, ThumbSide);
        var thumbUrl = await SaveWebp(thumb, $"{baseKey}-thumb.webp", 78, ct);

        return new UploadedImage(url, thumbUrl, large.Width, large.Height);
    }

    private static SKBitmap Decode(Stream stream)
    {
        using var codec = SKCodec.Create(stream);
        if (codec is null || !AllowedFormats.Contains(codec.EncodedFormat))
            throw new ImageUploadException("The file is not a valid image.");
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
            throw new ImageUploadException("The image dimensions are too large.");

        var info = codec.Info.WithColorType(SKColorType.Rgba8888)
            .WithAlphaType(codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            throw new ImageUploadException("The file is not a valid image.");
        }
        return Orient(bitmap, codec.EncodedOrigin);
    }

    /// <summary>Applies the EXIF orientation so phone photos are not shown sideways.</summary>
    private static SKBitmap Orient(SKBitmap src, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return src;
        float w = src.Width, h = src.Height;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        // x' = ScaleX*x + SkewX*y + TransX ; y' = SkewY*x + ScaleY*y + TransY
        var m = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity,
        };
        var dst = new SKBitmap(swap ? src.Height : src.Width, swap ? src.Width : src.Height, src.ColorType, src.AlphaType);
        using (var canvas = new SKCanvas(dst))
        {
            canvas.SetMatrix(m);
            canvas.DrawBitmap(src, 0, 0);
        }
        src.Dispose();
        return dst;
    }

    private static SKBitmap Fit(SKBitmap src, int side)
    {
        var scale = Math.Min(1.0, (double)side / Math.Max(src.Width, src.Height));
        var w = Math.Max(1, (int)Math.Round(src.Width * scale));
        var h = Math.Max(1, (int)Math.Round(src.Height * scale));
        if (w == src.Width && h == src.Height) return src.Copy();
        return src.Resize(new SKImageInfo(w, h, src.ColorType, src.AlphaType),
                   new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
               ?? throw new ImageUploadException("The image could not be resized.");
    }

    private async Task<string> SaveWebp(SKBitmap bitmap, string key, int quality, CancellationToken ct)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Webp, quality)
                         ?? throw new ImageUploadException("The image could not be encoded.");
        await using var ms = new MemoryStream(data.ToArray());
        return await store.SaveAsync(key, ms, "image/webp", ct);
    }
}
