using System.Security.Claims;
using Wasel.Api.Domain;

namespace Wasel.Api.Auth;

/// <summary>
/// Who is calling and which company they may see. Built only from the signed token: the company is
/// never read from the request body, the query string or a header the client controls.
/// </summary>
public sealed class TenantContext
{
    public int UserId { get; init; }
    public int CompanyId { get; init; }
    public CompanyRole Role { get; init; }
    public string Email { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;

    public bool IsOwner => Role == CompanyRole.Owner;
    public bool CanManageImports => Role is CompanyRole.Owner or CompanyRole.OperationsManager or CompanyRole.WarehouseManager;
    public bool CanManageCatalog => Role is CompanyRole.Owner or CompanyRole.OperationsManager or CompanyRole.WarehouseManager;

    public static TenantContext? FromClaims(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true) return null;
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        var company = user.FindFirstValue(WaselClaims.CompanyId);
        var role = user.FindFirstValue(WaselClaims.Role);
        if (!int.TryParse(id, out var userId) || !int.TryParse(company, out var companyId)) return null;
        if (!Enum.TryParse<CompanyRole>(role, out var parsed)) return null;
        return new TenantContext
        {
            UserId = userId,
            CompanyId = companyId,
            Role = parsed,
            Email = user.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            DisplayName = user.FindFirstValue(ClaimTypes.Name) ?? string.Empty
        };
    }
}

public static class WaselClaims
{
    public const string CompanyId = "company_id";
    public const string CompanyName = "company_name";
    public const string Role = "wasel_role";
}
