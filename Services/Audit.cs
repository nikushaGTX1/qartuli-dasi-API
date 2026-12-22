using Qartuli_Dasi.Auth;
using Qartuli_Dasi.Data;

namespace Qartuli_Dasi.Services;

/// <summary>Records who changed what. Entries are saved with the caller's next SaveChanges.</summary>
public class Audit(AppDbContext db, IHttpContextAccessor http)
{
    public void Log(string action, string entity, object? entityId = null, string? details = null)
    {
        var ctx = http.HttpContext;
        db.AuditLog.Add(new AuditEntry
        {
            UserId = ctx?.User.UserId(),
            UserEmail = ctx?.User.UserEmail() ?? "",
            Action = action,
            Entity = entity,
            EntityId = entityId?.ToString(),
            Details = details is { Length: > 1000 } ? details[..1000] : details,
            Ip = ctx?.Connection.RemoteIpAddress?.ToString(),
        });
    }
}
