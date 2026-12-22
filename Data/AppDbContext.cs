using Microsoft.EntityFrameworkCore;

namespace Qartuli_Dasi.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();
    public DbSet<NewsArticle> News => Set<NewsArticle>();
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<Photo> Photos => Set<Photo>();
    public DbSet<TeamMember> TeamMembers => Set<TeamMember>();
    public DbSet<RegionOffice> Regions => Set<RegionOffice>();
    public DbSet<SiteText> SiteTexts => Set<SiteText>();
    public DbSet<SiteSetting> SiteSettings => Set<SiteSetting>();
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AdminUser>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.DisplayName).HasMaxLength(100);
            e.Property(x => x.Role).HasMaxLength(20);
            e.Property(x => x.SecurityStamp).HasMaxLength(64);
        });

        b.Entity<NewsArticle>(e =>
        {
            e.Property(x => x.Category).HasMaxLength(20);
            e.Property(x => x.CoverImageUrl).HasMaxLength(500);
            e.ComplexProperty(x => x.Title);
            e.ComplexProperty(x => x.Summary);
            e.ComplexProperty(x => x.Body);
            e.HasIndex(x => new { x.IsPublished, x.PublishedOn });
        });

        b.Entity<Video>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.YoutubeUrl).HasMaxLength(300);
            e.ComplexProperty(x => x.Title);
            e.ComplexProperty(x => x.Show);
            e.ComplexProperty(x => x.Channel);
        });

        b.Entity<Photo>(e =>
        {
            e.Property(x => x.ImageUrl).HasMaxLength(500);
            e.Property(x => x.ThumbUrl).HasMaxLength(500);
            e.ComplexProperty(x => x.Caption);
        });

        b.Entity<TeamMember>(e =>
        {
            e.Property(x => x.PhotoUrl).HasMaxLength(500);
            e.ComplexProperty(x => x.Name);
            e.ComplexProperty(x => x.Position);
            e.ComplexProperty(x => x.Bio);
        });

        b.Entity<RegionOffice>(e =>
        {
            e.Property(x => x.Phone).HasMaxLength(50);
            e.ComplexProperty(x => x.Name);
            e.ComplexProperty(x => x.Center);
            e.ComplexProperty(x => x.Address);
        });

        b.Entity<SiteText>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(200);
        });

        b.Entity<SiteSetting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Value).HasMaxLength(1000);
        });

        b.Entity<Submission>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(20);
            e.HasIndex(x => new { x.Type, x.CreatedAt });
        });

        b.Entity<AuditEntry>(e =>
        {
            e.Property(x => x.UserEmail).HasMaxLength(200);
            e.Property(x => x.Action).HasMaxLength(50);
            e.Property(x => x.Entity).HasMaxLength(50);
            e.Property(x => x.EntityId).HasMaxLength(200);
            e.Property(x => x.Ip).HasMaxLength(64);
            e.HasIndex(x => x.At);
        });
    }
}
