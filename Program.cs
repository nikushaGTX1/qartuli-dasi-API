using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Qartuli_Dasi.Auth;
using Qartuli_Dasi.Data;
using Qartuli_Dasi.Endpoints;
using Qartuli_Dasi.Services;

// wwwroot must exist at startup, or locally stored uploads (no R2) are never served.
try { Directory.CreateDirectory(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads")); }
catch (IOException) { /* read-only container: images go to R2 there */ }
catch (UnauthorizedAccessException) { }

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Railway (and most hosts) give the port in $PORT.
if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } port)
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// ---------- database ----------
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(ConnectionString(config)));

// ---------- auth ----------
var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Secret.Length < 32)
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Jwt__Secret must be set to a random value of at least 32 characters.");
    jwt.Secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)); // dev only: tokens reset on restart
}
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<TokenService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = jwt.Key,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClaimNames.Name,
            RoleClaimType = ClaimNames.Role,
        };
        o.Events = new JwtBearerEvents
        {
            // Reject tokens of deleted / deactivated users, or issued before a password or role change.
            OnTokenValidated = async ctx =>
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var id = ctx.Principal?.UserId();
                var stamp = ctx.Principal?.FindFirst(ClaimNames.Stamp)?.Value;
                var user = id is null ? null : await db.AdminUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
                if (user is null || !user.IsActive || user.SecurityStamp != stamp)
                    ctx.Fail("Session is no longer valid.");
            },
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Editor, p => p.RequireAuthenticatedUser().RequireRole(Roles.Editor, Roles.SuperAdmin))
    .AddPolicy(Policies.SuperAdmin, p => p.RequireAuthenticatedUser().RequireRole(Roles.SuperAdmin));

// ---------- rate limiting (per client IP) ----------
// Sign-in attempts per IP per 5 minutes (RateLimits__Login; raised only for local tests).
var loginLimit = Math.Max(1, config.GetValue<int?>("RateLimits:Login") ?? 8);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(ClientIp(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = loginLimit, Window = TimeSpan.FromMinutes(5) }));
    o.AddPolicy("forms", http => RateLimitPartition.GetFixedWindowLimiter(ClientIp(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(10) }));
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        RateLimitPartition.GetFixedWindowLimiter(ClientIp(http),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) }));
});

// ---------- CORS: only the site's own domains ----------
var origins = (config["Cors:Origins"] ?? "http://localhost:4200")
    .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(origins)
    .WithMethods("GET", "POST", "PUT", "DELETE")
    .WithHeaders("Authorization", "Content-Type")
    .SetPreflightMaxAge(TimeSpan.FromHours(1))));

// ---------- uploads ----------
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = ImageProcessor.MaxBytes + 1024 * 1024);
var r2 = config.GetSection("R2").Get<R2Options>() ?? new R2Options();
if (r2.IsConfigured)
    builder.Services.AddSingleton<IFileStore>(new R2FileStore(r2));
else
    builder.Services.AddScoped<IFileStore, LocalFileStore>();
builder.Services.AddScoped<ImageProcessor>();
builder.Services.AddScoped<VideoUploader>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Audit>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

// Behind Railway's proxy: trust X-Forwarded-For / -Proto so rate limits see the real visitor IP.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    if (ctx.Request.Path.StartsWithSegments("/api/admin") || ctx.Request.Path.StartsWithSegments("/api/auth"))
        h.CacheControl = "no-store";
    await next();
});

if (app.Environment.IsDevelopment())
    app.MapOpenApi();
else
    app.UseHsts();

if (!r2.IsConfigured)
{
    app.Logger.LogWarning("R2 is not configured — uploaded images are saved to wwwroot/uploads (fine for local testing only).");
    app.UseStaticFiles();
}

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapAuthEndpoints();
app.MapPublicEndpoints();
app.MapAdminContentEndpoints();
app.MapAdminUserEndpoints();

await Seeder.RunAsync(app.Services, config, app.Logger);

app.Run();

static string ClientIp(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

/// <summary>Accepts ConnectionStrings:Default, or Railway's DATABASE_URL (postgresql://user:pass@host:port/db).</summary>
static string ConnectionString(IConfiguration config)
{
    var url = config["DATABASE_URL"];
    if (!string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme.StartsWith("postgres"))
    {
        var userInfo = uri.UserInfo.Split(':', 2);
        return new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "",
            Database = uri.AbsolutePath.TrimStart('/'),
            SslMode = SslMode.Prefer,
        }.ConnectionString;
    }
    return config.GetConnectionString("Default")
           ?? throw new InvalidOperationException("Set ConnectionStrings__Default or DATABASE_URL.");
}

public partial class Program;
