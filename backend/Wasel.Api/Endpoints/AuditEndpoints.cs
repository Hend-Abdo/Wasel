using Microsoft.EntityFrameworkCore;
using Wasel.Api.Auth;
using Wasel.Api.Data;

namespace Wasel.Api.Endpoints;

/// <summary>
/// A read-only view of the audit trail for the owner. Every write in the app already records a row
/// here; this endpoint is what makes those rows visible to the person responsible for them.
/// </summary>
public static class AuditEndpoints
{
    public static void MapAuditEndpoints(this WebApplication app)
    {
        app.MapGet("/api/audit", async (HttpContext http, WaselDbContext db, int? take, int? skip, string? eventType) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            if (!tenant.IsOwner)
                return Results.Json(new { error = "Only the owner can read the audit log." }, statusCode: 403);

            var limit = take is > 0 and <= 200 ? take.Value : 50;
            var offset = skip is > 0 ? skip.Value : 0;

            var query = db.AuditLogs.AsNoTracking()
                .Where(a => a.CompanyId == tenant.CompanyId || (a.CompanyId == null && a.EventType.StartsWith("auth.")));

            if (!string.IsNullOrWhiteSpace(eventType))
            {
                var filter = eventType.Trim();
                query = query.Where(a => a.EventType == filter);
            }

            // The total is counted over the same filter, so the page can say "showing 51-100 of 137"
            // without a second round trip from the client.
            var total = await query.CountAsync();

            var rows = await query
                .OrderByDescending(a => a.OccurredAt)
                .ThenByDescending(a => a.AuditLogId)
                .Skip(offset)
                .Take(limit)
                .Select(a => new
                {
                    a.AuditLogId,
                    a.OccurredAt,
                    a.EventType,
                    a.EntityType,
                    a.EntityId,
                    a.DetailsJson,
                    a.IpAddress,
                    ActorType = a.ActorType.ToString(),
                    ActorUserId = a.ActorUserId,
                    ActorName = db.AppUsers.Where(u => u.UserId == a.ActorUserId).Select(u => u.DisplayName).FirstOrDefault(),
                    ActorEmail = db.AppUsers.Where(u => u.UserId == a.ActorUserId).Select(u => u.Email).FirstOrDefault()
                })
                .ToListAsync();

            var actions = await db.AuditLogs.AsNoTracking()
                .Where(a => a.CompanyId == tenant.CompanyId || (a.CompanyId == null && a.EventType.StartsWith("auth.")))
                .Select(a => a.EventType)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();

            return Results.Ok(new
            {
                count = rows.Count,
                total,
                skip = offset,
                take = limit,
                hasMore = offset + rows.Count < total,
                actions,
                entries = rows
            });
        }).RequireAuthorization("OwnerOnly");
    }
}
