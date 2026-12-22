using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Qartuli_Dasi.Data;

/// <summary>Applies migrations and fills an empty database with the site's starting content.</summary>
public static class Seeder
{
    public static readonly Dictionary<string, string> DefaultSettings = new()
    {
        ["phone"] = "0322 881003",
        ["email"] = "",
        ["mapQuery"] = "წყნეთის გზატკეცილი 15, თბილისი",
        ["facebook"] = "https://www.facebook.com/",
        ["instagram"] = "https://www.instagram.com/",
        ["youtube"] = "https://www.youtube.com/",
        ["tiktok"] = "https://www.tiktok.com/",
    };

    public static async Task RunAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.Database.MigrateAsync();

        await SeedFirstAdminAsync(db, config, logger);

        foreach (var (key, value) in DefaultSettings)
        {
            if (!await db.SiteSettings.AnyAsync(s => s.Key == key))
                db.SiteSettings.Add(new SiteSetting { Key = key, Value = value });
        }

        if (!await db.TeamMembers.AnyAsync())
        {
            db.TeamMembers.Add(new TeamMember
            {
                IsChairman = true,
                SortOrder = 0,
                PhotoUrl = "images/chairman.jpg",
                Name = L("ჯონდი ბაღათურია", "Jondi Bagaturia", "Джонди Багатурия"),
                Position = L("პარტიის დამფუძნებელი და თავმჯდომარე", "Founder and chairman of the party", "Основатель и председатель партии"),
                Bio = L(
                    "ჯონდი ბაღათურიამ ქართული დასი 2007 წლის იანვარში დააარსა. 2008 წლის საპარლამენტო არჩევნებში იგი საქართველოს პარლამენტის წევრად აირჩიეს.",
                    "Jondi Bagaturia founded Kartuli Dasi in January 2007. In the 2008 parliamentary elections he was elected a Member of the Parliament of Georgia.",
                    "Джонди Багатурия основал «Картули Даси» в январе 2007 года. На парламентских выборах 2008 года он был избран депутатом Парламента Грузии."),
            });
        }

        if (!await db.Regions.AnyAsync())
        {
            (string ka, string en, string ru, string cKa, string cEn, string cRu)[] regions =
            [
                ("თბილისი", "Tbilisi", "Тбилиси", "თბილისი", "Tbilisi", "Тбилиси"),
                ("აჭარა", "Adjara", "Аджария", "ბათუმი", "Batumi", "Батуми"),
                ("გურია", "Guria", "Гурия", "ოზურგეთი", "Ozurgeti", "Озургети"),
                ("იმერეთი", "Imereti", "Имеретия", "ქუთაისი", "Kutaisi", "Кутаиси"),
                ("კახეთი", "Kakheti", "Кахетия", "თელავი", "Telavi", "Телави"),
                ("მცხეთა-მთიანეთი", "Mtskheta-Mtianeti", "Мцхета-Мтианети", "მცხეთა", "Mtskheta", "Мцхета"),
                ("რაჭა-ლეჩხუმი და ქვემო სვანეთი", "Racha-Lechkhumi and Kvemo Svaneti", "Рача-Лечхуми и Квемо Сванети", "ამბროლაური", "Ambrolauri", "Амбролаури"),
                ("სამეგრელო-ზემო სვანეთი", "Samegrelo-Zemo Svaneti", "Самегрело-Земо Сванети", "ზუგდიდი", "Zugdidi", "Зугдиди"),
                ("სამცხე-ჯავახეთი", "Samtskhe-Javakheti", "Самцхе-Джавахети", "ახალციხე", "Akhaltsikhe", "Ахалцихе"),
                ("ქვემო ქართლი", "Kvemo Kartli", "Квемо Картли", "რუსთავი", "Rustavi", "Рустави"),
                ("შიდა ქართლი", "Shida Kartli", "Шида Картли", "გორი", "Gori", "Гори"),
            ];
            for (var i = 0; i < regions.Length; i++)
            {
                var r = regions[i];
                db.Regions.Add(new RegionOffice
                {
                    SortOrder = i,
                    Name = L(r.ka, r.en, r.ru),
                    Center = L(r.cKa, r.cEn, r.cRu),
                });
            }
        }

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Creates the first super-admin from the Admin__Email / Admin__Password settings,
    /// only when the database has no admin accounts yet.
    /// </summary>
    private static async Task SeedFirstAdminAsync(AppDbContext db, IConfiguration config, ILogger logger)
    {
        if (await db.AdminUsers.AnyAsync()) return;

        var email = config["Admin:Email"]?.Trim().ToLowerInvariant();
        var password = config["Admin:Password"];
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
        {
            logger.LogWarning("No admin accounts exist. Set Admin__Email and Admin__Password to create the first super-admin.");
            return;
        }
        if (PasswordRules.Check(password) is { } problem)
        {
            logger.LogError("Admin__Password is not strong enough ({Problem}); first super-admin was not created.", problem);
            return;
        }

        var user = new AdminUser
        {
            Email = email,
            DisplayName = config["Admin:Name"] ?? "Administrator",
            Role = Roles.SuperAdmin,
        };
        user.PasswordHash = new PasswordHasher<AdminUser>().HashPassword(user, password);
        db.AdminUsers.Add(user);
        await db.SaveChangesAsync();
        logger.LogInformation("Created the first super-admin {Email}.", email);
    }

    private static LocalizedText L(string ka, string en, string ru) => new() { Ka = ka, En = en, Ru = ru };
}

public static class PasswordRules
{
    public const int MinLength = 10;

    /// <summary>Returns a problem description, or null when the password is acceptable.</summary>
    public static string? Check(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            return $"at least {MinLength} characters";
        if (password.Length > 128) return "at most 128 characters";
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            return "must contain letters and digits";
        return null;
    }
}
