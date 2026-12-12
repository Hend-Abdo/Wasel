using Microsoft.EntityFrameworkCore;
using Wasel.Api.Auth;
using Wasel.Api.Domain;

namespace Wasel.Api.Data;

/// <summary>
/// An optional, explicit seed for local and demo runs: one owner account attached to the demo company
/// so somebody can sign in to the sample data. It does nothing unless WASEL_SEED_DEMO=true, and it
/// never creates a password the operator did not set, so a deployment cannot end up with a default
/// credential nobody chose.
/// </summary>
public static class DemoSeed
{
    public static async Task RunAsync(WebApplication app)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("WASEL_SEED_DEMO"), "true", StringComparison.OrdinalIgnoreCase))
            return;

        var email = (Environment.GetEnvironmentVariable("WASEL_SEED_OWNER_EMAIL") ?? "owner@wasel.local").Trim().ToLowerInvariant();
        var password = Environment.GetEnvironmentVariable("WASEL_SEED_OWNER_PASSWORD");
        var displayName = Environment.GetEnvironmentVariable("WASEL_SEED_OWNER_NAME") ?? "Hend Abdo";
        var logger = app.Logger;

        if (string.IsNullOrWhiteSpace(password) || password.Length < 10)
        {
            logger.LogWarning("WASEL_SEED_DEMO is set but WASEL_SEED_OWNER_PASSWORD is missing or shorter than 10 characters, so no demo owner was created.");
            return;
        }

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaselDbContext>();
        db.TenantCompanyId = 0;

        var company = await db.Companies.OrderBy(c => c.CompanyId).FirstOrDefaultAsync();
        if (company is null)
        {
            company = new Company
            {
                Name = "Wasel Demo Distribution",
                CurrencyCode = "EGP",
                TimeZoneId = "Africa/Cairo",
                DefaultLeadTimeDays = 7,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.Companies.Add(company);
            await db.SaveChangesAsync();
        }

        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null)
        {
            user = new AppUser
            {
                Email = email,
                DisplayName = displayName,
                PasswordHash = PasswordHasher.Hash(password),
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
            logger.LogInformation("Seeded demo owner {Email} in company #{CompanyId}.", email, company.CompanyId);
        }
        else if (string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            user.PasswordHash = PasswordHasher.Hash(password);
            await db.SaveChangesAsync();
            logger.LogInformation("Set a password for the existing account {Email}.", email);
        }

        if (!await db.CompanyUsers.AnyAsync(c => c.CompanyId == company.CompanyId && c.UserId == user.UserId))
        {
            db.CompanyUsers.Add(new CompanyUser
            {
                CompanyId = company.CompanyId,
                UserId = user.UserId,
                Role = CompanyRole.Owner,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
    }
}
