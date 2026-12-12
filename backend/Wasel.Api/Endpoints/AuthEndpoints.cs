using Microsoft.EntityFrameworkCore;
using Wasel.Api.Auth;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Endpoints;

public sealed record RegisterRequest(string CompanyName, string Email, string DisplayName, string Password);
public sealed record LoginRequest(string Email, string Password);
public sealed record CreateUserRequest(string Email, string DisplayName, string Password, string Role);

public sealed record UserView(int UserId, string Email, string DisplayName, string Role, bool IsActive, DateTime? LastLoginAt);
public sealed record SessionView(string Token, DateTime ExpiresAt, UserView User, int CompanyId, string CompanyName);

/// <summary>
/// Registration, sign-in and user management. A token carries the user, their company and their role;
/// every other endpoint reads the company from that token and never from anything the caller sends.
/// </summary>
public static class AuthEndpoints
{
    private const int MinPasswordLength = 10;
    private const int MaxFailedLogins = 5;
    private static readonly TimeSpan Lockout = TimeSpan.FromMinutes(15);

    public static void MapAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/register", async (RegisterRequest body, WaselDbContext db, TokenService tokens) =>
        {
            var email = (body.Email ?? string.Empty).Trim().ToLowerInvariant();
            var companyName = (body.CompanyName ?? string.Empty).Trim();
            var displayName = (body.DisplayName ?? string.Empty).Trim();
            if (companyName.Length is < 2 or > 200)
                return Results.BadRequest(new { error = "Give the company a name between 2 and 200 characters." });
            if (!IsEmail(email))
                return Results.BadRequest(new { error = "That email address is not valid." });
            if (displayName.Length == 0) displayName = email.Split('@')[0];
            var passwordProblem = PasswordProblem(body.Password);
            if (passwordProblem is not null) return Results.BadRequest(new { error = passwordProblem });

            db.TenantCompanyId = 0;
            if (await db.AppUsers.AnyAsync(u => u.Email == email))
                return Results.Conflict(new { error = "An account with that email already exists. Sign in instead." });

            var company = new Company
            {
                Name = companyName,
                CurrencyCode = "EGP",
                TimeZoneId = "Africa/Cairo",
                DefaultLeadTimeDays = 7,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.Companies.Add(company);
            await db.SaveChangesAsync();

            var user = new AppUser
            {
                Email = email,
                DisplayName = displayName,
                PasswordHash = PasswordHasher.Hash(body.Password),
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();

            db.CompanyUsers.Add(new CompanyUser
            {
                CompanyId = company.CompanyId,
                UserId = user.UserId,
                Role = CompanyRole.Owner,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            var issued = tokens.Issue(user, company, CompanyRole.Owner);
            return Results.Ok(new SessionView(issued.Token, issued.ExpiresAt,
                new UserView(user.UserId, user.Email, user.DisplayName, nameof(CompanyRole.Owner), true, null),
                company.CompanyId, company.Name));
        });

        app.MapPost("/api/auth/login", async (LoginRequest body, WaselDbContext db, TokenService tokens) =>
        {
            var email = (body.Email ?? string.Empty).Trim().ToLowerInvariant();
            if (!IsEmail(email) || string.IsNullOrEmpty(body.Password))
                return Results.BadRequest(new { error = "Enter your email and password." });

            db.TenantCompanyId = 0;
            var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Email == email);
            // Same answer whether the address is unknown or the password is wrong: the response must not
            // tell an attacker which addresses exist.
            if (user is null || !user.IsActive)
                return Results.Json(new { error = "Email or password is incorrect." }, statusCode: 401);
            if (user.LockoutEndAt is { } until && until > DateTime.UtcNow)
                return Results.Json(new { error = $"Too many failed attempts. Try again after {until:HH:mm} UTC." }, statusCode: 423);

            if (!PasswordHasher.Verify(body.Password, user.PasswordHash))
            {
                user.FailedLoginCount++;
                if (user.FailedLoginCount >= MaxFailedLogins)
                {
                    user.LockoutEndAt = DateTime.UtcNow.Add(Lockout);
                    user.FailedLoginCount = 0;
                }
                await db.SaveChangesAsync();
                return Results.Json(new { error = "Email or password is incorrect." }, statusCode: 401);
            }

            var membership = await db.CompanyUsers.Include(c => c.Company)
                .Where(c => c.UserId == user.UserId && c.IsActive)
                .OrderBy(c => c.CompanyId)
                .FirstOrDefaultAsync();
            if (membership?.Company is null)
                return Results.Json(new { error = "This account is not a member of any company." }, statusCode: 403);

            user.FailedLoginCount = 0;
            user.LockoutEndAt = null;
            user.LastLoginAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            var issued = tokens.Issue(user, membership.Company, membership.Role);
            return Results.Ok(new SessionView(issued.Token, issued.ExpiresAt,
                new UserView(user.UserId, user.Email, user.DisplayName, membership.Role.ToString(), true, user.LastLoginAt),
                membership.Company.CompanyId, membership.Company.Name));
        });

        app.MapGet("/api/auth/me", async (HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            db.TenantCompanyId = tenant.CompanyId;
            var membership = await db.CompanyUsers.AsNoTracking()
                .Include(c => c.Company)
                .FirstOrDefaultAsync(c => c.UserId == tenant.UserId && c.CompanyId == tenant.CompanyId);
            if (membership?.Company is null) return Results.Unauthorized();
            return Results.Ok(new
            {
                user = new UserView(tenant.UserId, tenant.Email, tenant.DisplayName, membership.Role.ToString(),
                    membership.IsActive, null),
                companyId = membership.Company.CompanyId,
                companyName = membership.Company.Name,
                currency = membership.Company.CurrencyCode,
                role = membership.Role.ToString(),
                permissions = new
                {
                    manageImports = tenant.CanManageImports,
                    manageCatalog = tenant.CanManageCatalog,
                    manageUsers = tenant.IsOwner
                }
            });
        }).RequireAuthorization("WaselUser");

        app.MapGet("/api/auth/users", async (HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            db.TenantCompanyId = tenant.CompanyId;
            var users = await db.CompanyUsers.AsNoTracking()
                .Include(c => c.User)
                .Where(c => c.CompanyId == tenant.CompanyId)
                .OrderBy(c => c.User!.DisplayName)
                .Select(c => new UserView(c.UserId, c.User!.Email, c.User.DisplayName, c.Role.ToString(),
                    c.IsActive, c.User.LastLoginAt))
                .ToListAsync();
            return Results.Ok(new { companyId = tenant.CompanyId, users });
        }).RequireAuthorization("WaselUser");

        app.MapPost("/api/auth/users", async (CreateUserRequest body, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            if (!tenant.IsOwner)
                return Results.Json(new { error = "Only the owner can add people to the company." }, statusCode: 403);

            var email = (body.Email ?? string.Empty).Trim().ToLowerInvariant();
            if (!IsEmail(email)) return Results.BadRequest(new { error = "That email address is not valid." });
            if (!Enum.TryParse<CompanyRole>(body.Role, true, out var role))
                return Results.BadRequest(new { error = "Role must be one of Owner, OperationsManager, WarehouseManager or SalesSupervisor." });
            var passwordProblem = PasswordProblem(body.Password);
            if (passwordProblem is not null) return Results.BadRequest(new { error = passwordProblem });

            db.TenantCompanyId = tenant.CompanyId;
            var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Email == email);
            if (user is null)
            {
                user = new AppUser
                {
                    Email = email,
                    DisplayName = string.IsNullOrWhiteSpace(body.DisplayName) ? email.Split('@')[0] : body.DisplayName.Trim(),
                    PasswordHash = PasswordHasher.Hash(body.Password),
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };
                db.AppUsers.Add(user);
                await db.SaveChangesAsync();
            }
            else if (await db.CompanyUsers.AnyAsync(c => c.CompanyId == tenant.CompanyId && c.UserId == user.UserId))
            {
                return Results.Conflict(new { error = "That person is already in this company." });
            }

            db.CompanyUsers.Add(new CompanyUser
            {
                CompanyId = tenant.CompanyId,
                UserId = user.UserId,
                Role = role,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return Results.Ok(new UserView(user.UserId, user.Email, user.DisplayName, role.ToString(), true, user.LastLoginAt));
        }).RequireAuthorization("OwnerOnly");

        app.MapPost("/api/auth/users/{userId:int}/deactivate", async (int userId, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            if (!tenant.IsOwner)
                return Results.Json(new { error = "Only the owner can deactivate a member." }, statusCode: 403);
            if (userId == tenant.UserId)
                return Results.BadRequest(new { error = "You cannot deactivate your own membership." });

            db.TenantCompanyId = tenant.CompanyId;
            var membership = await db.CompanyUsers.FirstOrDefaultAsync(c => c.CompanyId == tenant.CompanyId && c.UserId == userId);
            if (membership is null) return Results.NotFound(new { error = "That person is not in your company." });
            membership.IsActive = false;
            await db.SaveChangesAsync();
            return Results.Ok(new { userId, active = false });
        }).RequireAuthorization("OwnerOnly");
    }

    private static bool IsEmail(string email)
    {
        if (email.Length is < 5 or > 256) return false;
        var at = email.IndexOf('@');
        return at > 0 && at < email.Length - 3 && email.IndexOf('@', at + 1) < 0 && email.Contains('.');
    }

    private static string? PasswordProblem(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
            return $"Use a password of at least {MinPasswordLength} characters.";
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            return "Use a password with at least one letter and one digit.";
        return null;
    }
}
