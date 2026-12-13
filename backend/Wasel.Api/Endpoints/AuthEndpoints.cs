using System.Security.Cryptography;
using Wasel.Api.Security;
using Microsoft.EntityFrameworkCore;
using Wasel.Api.Auth;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Endpoints;

public sealed record RegisterRequest(string CompanyName, string Email, string DisplayName, string Password);
public sealed record LoginRequest(string Email, string Password);
public sealed record CreateUserRequest(string Email, string DisplayName, string Password, string Role);
public sealed record ResetPasswordRequest(string Email, string Code, string NewPassword);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record ChangeRoleRequest(string Role);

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

    // How hard a single address may push before it is stopped, whatever account it is aiming at.
    private static int AddressAttempts => EnvInt("WASEL_LOCKOUT_ATTEMPTS", 10);
    private static TimeSpan AddressWindow => TimeSpan.FromMinutes(EnvInt("WASEL_LOCKOUT_WINDOW_MINUTES", 15));
    private static TimeSpan AddressLockout => TimeSpan.FromMinutes(EnvInt("WASEL_LOCKOUT_MINUTES", 15));

    // The per-account lockout the database enforces, separate from the address throttle above.
    private static TimeSpan AccountLockout => TimeSpan.FromMinutes(EnvInt("WASEL_ACCOUNT_LOCKOUT_MINUTES", 15));

    private static int EnvInt(string name, int fallback)
        => int.TryParse(Environment.GetEnvironmentVariable(name), out var value) && value > 0 ? value : fallback;

    private static string Address(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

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

        app.MapPost("/api/auth/login", async (LoginRequest body, HttpContext http, WaselDbContext db, TokenService tokens) =>
        {
            var email = (body.Email ?? string.Empty).Trim().ToLowerInvariant();
            if (!IsEmail(email) || string.IsNullOrEmpty(body.Password))
                return Results.BadRequest(new { error = "Enter your email and password." });

            var address = Address(http);
            var addressKey = "login:" + address;
            if (AttemptThrottle.IsLocked(addressKey, out var retryAfter))
                return TooMany(retryAfter, "Too many sign-in attempts from this address.");

            db.TenantCompanyId = 0;
            var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Email == email);
            // Same answer whether the address is unknown or the password is wrong: the response must not
            // tell an attacker which addresses exist.
            if (user is null || !user.IsActive)
            {
                // Unknown addresses are counted against the caller too: otherwise trying many
                // different emails would never trip the address throttle.
                if (AttemptThrottle.RegisterFailure(addressKey, AddressAttempts, AddressWindow, AddressLockout))
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        CompanyId = null,
                        ActorType = ActorType.System,
                        EventType = "auth.lockout",
                        EntityType = "AppUser",
                        IpAddress = address,
                        DetailsJson = "{\"scope\":\"address\"}",
                        OccurredAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
                    });
                    await db.SaveChangesAsync();
                    return TooMany(AddressLockout, "Too many sign-in attempts from this address.");
                }
                return Results.Json(new { error = "Email or password is incorrect." }, statusCode: 401);
            }
            if (user.LockoutEndAt is { } until && until > DateTime.UtcNow)
                return Results.Json(new { error = $"Too many failed attempts. Try again after {until:HH:mm} UTC." }, statusCode: 423);

            if (!PasswordHasher.Verify(body.Password, user.PasswordHash))
            {
                user.FailedLoginCount++;
                var accountLocked = false;
                if (user.FailedLoginCount >= MaxFailedLogins)
                {
                    user.LockoutEndAt = DateTime.UtcNow.Add(AccountLockout);
                    user.FailedLoginCount = 0;
                    accountLocked = true;
                }
                var addressLocked = AttemptThrottle.RegisterFailure(addressKey, AddressAttempts, AddressWindow, AddressLockout);
                if (accountLocked || addressLocked)
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        CompanyId = null,
                        ActorType = ActorType.System,
                        EventType = "auth.lockout",
                        EntityType = "AppUser",
                        EntityId = user.UserId,
                        IpAddress = address,
                        DetailsJson = accountLocked ? "{\"scope\":\"account\"}" : "{\"scope\":\"address\"}",
                        OccurredAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
                    });
                }
                await db.SaveChangesAsync();
                if (addressLocked)
                    return TooMany(AddressLockout, "Too many sign-in attempts from this address.");
                if (accountLocked)
                    return Results.Json(new { error = "Too many failed attempts. Try again in " + (int)AccountLockout.TotalMinutes + " minutes." }, statusCode: 423);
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
            AttemptThrottle.Clear(addressKey);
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
        }).RequireAuthorization("OwnerOnly");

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
            var membership = await db.CompanyUsers.Include(c => c.User).FirstOrDefaultAsync(c => c.CompanyId == tenant.CompanyId && c.UserId == userId);
            if (membership is null) return Results.NotFound(new { error = "That person is not in your company." });
            if (IsSystemAccount(membership.User?.Email))
                return Results.BadRequest(new { error = "The import account cannot be deactivated: imports would stop working." });
            membership.IsActive = false;
            await db.SaveChangesAsync();
            return Results.Ok(new { userId, active = false });
        }).RequireAuthorization("OwnerOnly");

        app.MapPost("/api/auth/users/{userId:int}/activate", async (int userId, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            if (!tenant.IsOwner)
                return Results.Json(new { error = "Only the owner can reactivate a member." }, statusCode: 403);

            db.TenantCompanyId = tenant.CompanyId;
            var membership = await db.CompanyUsers.FirstOrDefaultAsync(c => c.CompanyId == tenant.CompanyId && c.UserId == userId);
            if (membership is null) return Results.NotFound(new { error = "That person is not in your company." });
            membership.IsActive = true;
            var code = OneTimeCode();
            db.PasswordResets.Add(new PasswordReset
            {
                UserId = userId,
                CodeHash = PasswordHasher.Hash(code.Replace("-", string.Empty)),
                ExpiresAt = DateTime.SpecifyKind(DateTime.UtcNow.AddMinutes(30), DateTimeKind.Unspecified),
                IssuedByUserId = tenant.UserId,
                CreatedAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
            });
            await db.SaveChangesAsync();
            return Results.Ok(new { userId, active = true, code, expiresAt = DateTime.UtcNow.AddMinutes(30) });
        }).RequireAuthorization("OwnerOnly");

        // A person's role can be changed later, but never in a way that leaves the company without an
        // active owner, and never your own role: an owner who demotes themselves locks everyone out.
        app.MapPost("/api/auth/users/{userId:int}/role", async (int userId, ChangeRoleRequest body, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            if (!tenant.IsOwner)
                return Results.Json(new { error = "Only the owner can change a role." }, statusCode: 403);
            if (userId == tenant.UserId)
                return Results.BadRequest(new { error = "You cannot change your own role." });
            if (!Enum.TryParse<CompanyRole>(body.Role, true, out var role))
                return Results.BadRequest(new { error = "That role does not exist." });

            db.TenantCompanyId = tenant.CompanyId;
            var membership = await db.CompanyUsers.FirstOrDefaultAsync(c => c.CompanyId == tenant.CompanyId && c.UserId == userId);
            if (membership is null) return Results.NotFound(new { error = "That person is not in your company." });

            if (membership.Role == CompanyRole.Owner && role != CompanyRole.Owner)
            {
                var owners = await db.CompanyUsers.CountAsync(c => c.CompanyId == tenant.CompanyId && c.Role == CompanyRole.Owner && c.IsActive);
                if (owners <= 1)
                    return Results.BadRequest(new { error = "The company needs at least one active owner." });
            }

            var before = membership.Role.ToString();
            membership.Role = role;
            db.AuditLogs.Add(new AuditLog
            {
                CompanyId = tenant.CompanyId,
                ActorType = ActorType.User,
                ActorUserId = tenant.UserId,
                EventType = "user.role.changed",
                EntityType = "CompanyUser",
                EntityId = userId,
                DetailsJson = $"{{\"from\":\"{before}\",\"to\":\"{role}\"}}",
                OccurredAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
            });
            await db.SaveChangesAsync();
            return Results.Ok(new { userId, role = role.ToString() });
        }).RequireAuthorization("OwnerOnly");

        // Removing a person from the company keeps their account, so their history and audit rows stay
        // attached, but they can no longer sign in to this company.
        app.MapDelete("/api/auth/users/{userId:int}", async (int userId, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            if (!tenant.IsOwner)
                return Results.Json(new { error = "Only the owner can remove a member." }, statusCode: 403);
            if (userId == tenant.UserId)
                return Results.BadRequest(new { error = "You cannot remove your own membership." });

            db.TenantCompanyId = tenant.CompanyId;
            var membership = await db.CompanyUsers.Include(c => c.User).FirstOrDefaultAsync(c => c.CompanyId == tenant.CompanyId && c.UserId == userId);
            if (membership is null) return Results.NotFound(new { error = "That person is not in your company." });
            if (IsSystemAccount(membership.User?.Email))
                return Results.BadRequest(new { error = "The import account cannot be removed." });
            if (membership.Role == CompanyRole.Owner)
            {
                var owners = await db.CompanyUsers.CountAsync(c => c.CompanyId == tenant.CompanyId && c.Role == CompanyRole.Owner && c.IsActive);
                if (owners <= 1)
                    return Results.BadRequest(new { error = "The company needs at least one active owner." });
            }
            db.CompanyUsers.Remove(membership);
            await db.SaveChangesAsync();
            return Results.Ok(new { userId, removed = true });
        }).RequireAuthorization("OwnerOnly");

        // ---------------------------------------------------------------- password reset
        // No email is sent anywhere: an owner issues a one-time code and hands it over themselves. Only
        // the hash of the code is stored, it expires in 30 minutes, it works once, and five wrong
        // guesses burn it.

        app.MapPost("/api/auth/users/{userId:int}/reset-code", async (int userId, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            if (!tenant.IsOwner)
                return Results.Json(new { error = "Only the owner can reset a password." }, statusCode: 403);

            db.TenantCompanyId = tenant.CompanyId;
            var membership = await db.CompanyUsers.Include(c => c.User)
                .FirstOrDefaultAsync(c => c.CompanyId == tenant.CompanyId && c.UserId == userId);
            if (membership?.User is null)
                return Results.NotFound(new { error = "That person is not in your company." });

            var issueKey = "reset-code:" + tenant.UserId;
            if (AttemptThrottle.IsLocked(issueKey, out var issueRetry))
                return TooMany(issueRetry, "Too many reset codes issued. Wait a few minutes before issuing another.");

            // Ten codes in ten minutes is already unusual for one owner; past that, stop and audit it.
            if (AttemptThrottle.RegisterFailure(issueKey, 10, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10)))
            {
                db.AuditLogs.Add(new AuditLog
                {
                    CompanyId = tenant.CompanyId,
                    ActorType = ActorType.User,
                    ActorUserId = tenant.UserId,
                    EventType = "auth.lockout",
                    EntityType = "PasswordReset",
                    EntityId = userId,
                    DetailsJson = "{\"scope\":\"reset-code\"}",
                    OccurredAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
                });
                await db.SaveChangesAsync();
                return TooMany(TimeSpan.FromMinutes(10), "Too many reset codes issued. Wait a few minutes before issuing another.");
            }

            var code = OneTimeCode();
            var now = DateTime.UtcNow;
            db.PasswordResets.Add(new PasswordReset
            {
                UserId = userId,
                // Hash the code without its dashes: the person redeeming it may or may not type them.
                CodeHash = PasswordHasher.Hash(code.Replace("-", string.Empty)),
                ExpiresAt = now.AddMinutes(30),
                IssuedByUserId = tenant.UserId,
                CreatedAt = now
            });
            db.AuditLogs.Add(new AuditLog
            {
                CompanyId = tenant.CompanyId,
                ActorType = ActorType.User,
                ActorUserId = tenant.UserId,
                EventType = "password.reset.issued",
                EntityType = "AppUser",
                EntityId = userId,
                OccurredAt = now
            });
            await db.SaveChangesAsync();

            // The code is returned exactly once, here. It is not stored in clear anywhere.
            return Results.Ok(new
            {
                userId,
                email = membership.User.Email,
                displayName = membership.User.DisplayName,
                code,
                expiresAt = now.AddMinutes(30),
                note = "Give this code to the person directly. It works once and expires in 30 minutes."
            });
        }).RequireAuthorization("OwnerOnly");

        app.MapPost("/api/auth/reset-password", async (ResetPasswordRequest body, WaselDbContext db) =>
        {
            var email = (body.Email ?? string.Empty).Trim().ToLowerInvariant();
            var problem = PasswordProblem(body.NewPassword);
            if (problem is not null) return Results.BadRequest(new { error = problem });
            if (string.IsNullOrWhiteSpace(body.Code))
                return Results.BadRequest(new { error = "Enter the reset code you were given." });

            db.TenantCompanyId = 0;
            var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Email == email);
            // One answer for "no such account", "no code outstanding" and "wrong code": the caller must
            // not learn which of those is true.
            const string refused = "That reset code is not valid, has expired, or has already been used.";
            if (user is null || !user.IsActive)
                return Results.BadRequest(new { error = refused });

            // These columns are wall-clock timestamps, so the comparison value must be unspecified-kind
            // or Npgsql refuses to compare timestamp with timestamptz.
            var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified);
            var reset = await db.PasswordResets
                .Where(r => r.UserId == user.UserId && r.UsedAt == null && r.ExpiresAt > now)
                .OrderByDescending(r => r.PasswordResetId)
                .FirstOrDefaultAsync();
            if (reset is null) return Results.BadRequest(new { error = refused });

            var code = (body.Code ?? string.Empty).Trim().ToUpperInvariant().Replace("-", "");
            if (!PasswordHasher.Verify(code, reset.CodeHash))
            {
                reset.FailedAttempts++;
                if (reset.FailedAttempts >= 5) reset.UsedAt = now;
                await db.SaveChangesAsync();
                return Results.BadRequest(new { error = refused });
            }

            user.PasswordHash = PasswordHasher.Hash(body.NewPassword);
            user.FailedLoginCount = 0;
            user.LockoutEndAt = null;
            reset.UsedAt = now;
            db.AuditLogs.Add(new AuditLog
            {
                ActorType = ActorType.User,
                ActorUserId = user.UserId,
                EventType = "password.reset.completed",
                EntityType = "AppUser",
                EntityId = user.UserId,
                OccurredAt = now
            });
            await db.SaveChangesAsync();
            return Results.Ok(new { email = user.Email, reset = true });
        });

        app.MapPost("/api/auth/change-password", async (ChangePasswordRequest body, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            db.TenantCompanyId = 0;
            var user = await db.AppUsers.FirstOrDefaultAsync(u => u.UserId == tenant.UserId);
            if (user is null) return Results.Unauthorized();
            if (!PasswordHasher.Verify(body.CurrentPassword ?? string.Empty, user.PasswordHash))
                return Results.BadRequest(new { error = "The current password is not correct." });
            var problem = PasswordProblem(body.NewPassword);
            if (problem is not null) return Results.BadRequest(new { error = problem });
            if (body.NewPassword == body.CurrentPassword)
                return Results.BadRequest(new { error = "The new password must be different from the current one." });

            user.PasswordHash = PasswordHasher.Hash(body.NewPassword);
            db.AuditLogs.Add(new AuditLog
            {
                CompanyId = tenant.CompanyId,
                ActorType = ActorType.User,
                ActorUserId = user.UserId,
                EventType = "password.changed",
                EntityType = "AppUser",
                EntityId = user.UserId,
                OccurredAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return Results.Ok(new { changed = true });
        }).RequireAuthorization("WaselUser");
    }


    /// <summary>A ten-character code from an alphabet without look-alike letters, shown as XXXX-XXXX-XX.</summary>
    private static IResult TooMany(TimeSpan retryAfter, string message)
        => Results.Json(new
        {
            error = message,
            retryAfterSeconds = (int)Math.Ceiling(retryAfter.TotalSeconds)
        }, statusCode: 429);

    // The account the CSV import runs as. Deactivating or removing it would silently stop imports.
    private static bool IsSystemAccount(string? email)
        => string.Equals((email ?? string.Empty).Trim(), "system@wasel.local", StringComparison.OrdinalIgnoreCase);

    private static string OneTimeCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var chars = new char[10];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        var raw = new string(chars);
        return $"{raw[..4]}-{raw[4..8]}-{raw[8..]}";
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
