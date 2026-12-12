using Microsoft.EntityFrameworkCore;
using Wasel.Api.Auth;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Endpoints;

public sealed record ProductWriteRequest(string? Sku, string? Name, string? Category, string? UnitOfMeasure,
    int? LeadTimeDays, string? PreferredSupplierName, string? Barcode);

public sealed record WarehouseWriteRequest(string? Code, string? Name, bool? IsActive);

/// <summary>
/// Managing the catalogue: products and warehouses. Both are company-owned master data, so every write
/// takes the company from the token, refuses a duplicate code or SKU inside the company, and leaves an
/// audit row. Nothing here deletes: a product or warehouse that has stock or sales history is
/// deactivated instead, so the reports that reference it keep making sense.
/// </summary>
public static class CatalogEndpoints
{
    public static void MapCatalogEndpoints(this WebApplication app)
    {
        app.MapPost("/api/products", async (ProductWriteRequest body, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            db.TenantCompanyId = tenant.CompanyId;

            var problem = ValidateProduct(body, out var sku, out var name, out var unit, out var leadTime);
            if (problem is not null) return Results.BadRequest(new { error = problem });

            if (await db.Products.AnyAsync(p => p.Sku == sku))
                return Results.Conflict(new { error = $"A product with SKU {sku} already exists in this company." });

            var product = new Product
            {
                CompanyId = tenant.CompanyId,
                Sku = sku,
                Name = name,
                Category = Clean(body.Category),
                UnitOfMeasure = unit,
                LeadTimeDays = leadTime,
                PreferredSupplierName = Clean(body.PreferredSupplierName),
                Barcode = Clean(body.Barcode),
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.Products.Add(product);
            db.AuditLogs.Add(Audit(tenant, "product.created", "Product", null, new { sku, name }));
            await db.SaveChangesAsync();
            return Results.Created($"/api/products/{product.ProductId}", new { product.ProductId, product.Sku, product.Name });
        }).RequireAuthorization("ManageCatalog");

        app.MapPut("/api/products/{productId:int}", async (int productId, ProductWriteRequest body, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            db.TenantCompanyId = tenant.CompanyId;

            var product = await db.Products.FirstOrDefaultAsync(p => p.ProductId == productId);
            if (product is null) return Results.NotFound(new { error = "No product with that id in this company." });

            var problem = ValidateProduct(body, out var sku, out var name, out var unit, out var leadTime);
            if (problem is not null) return Results.BadRequest(new { error = problem });

            if (await db.Products.AnyAsync(p => p.Sku == sku && p.ProductId != productId))
                return Results.Conflict(new { error = $"Another product already uses SKU {sku}." });

            var before = new { product.Sku, product.Name, product.Category, product.UnitOfMeasure, product.LeadTimeDays, product.PreferredSupplierName };
            product.Sku = sku;
            product.Name = name;
            product.Category = Clean(body.Category);
            product.UnitOfMeasure = unit;
            product.LeadTimeDays = leadTime;
            product.PreferredSupplierName = Clean(body.PreferredSupplierName);
            product.Barcode = Clean(body.Barcode);
            product.UpdatedAt = DateTime.UtcNow;
            db.AuditLogs.Add(Audit(tenant, "product.updated", "Product", productId, new { before, after = new { sku, name } }));
            await db.SaveChangesAsync();
            return Results.Ok(new { product.ProductId, product.Sku, product.Name, product.IsActive });
        }).RequireAuthorization("ManageCatalog");

        // Deactivate and reactivate, never delete: stock and sales rows point at this product.
        app.MapPost("/api/products/{productId:int}/{action}", async (int productId, string action, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            var active = action.ToLowerInvariant() switch
            {
                "activate" => true,
                "deactivate" => false,
                _ => (bool?)null
            };
            if (active is null) return Results.BadRequest(new { error = "Use /activate or /deactivate." });

            db.TenantCompanyId = tenant.CompanyId;
            var product = await db.Products.FirstOrDefaultAsync(p => p.ProductId == productId);
            if (product is null) return Results.NotFound(new { error = "No product with that id in this company." });
            product.IsActive = active.Value;
            product.UpdatedAt = DateTime.UtcNow;
            db.AuditLogs.Add(Audit(tenant, active.Value ? "product.activated" : "product.deactivated", "Product", productId, new { product.Sku }));
            await db.SaveChangesAsync();
            return Results.Ok(new { product.ProductId, product.IsActive });
        }).RequireAuthorization("ManageCatalog");

        app.MapPost("/api/warehouses", async (WarehouseWriteRequest body, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            db.TenantCompanyId = tenant.CompanyId;

            var problem = ValidateWarehouse(body, out var code, out var name);
            if (problem is not null) return Results.BadRequest(new { error = problem });

            if (await db.Warehouses.AnyAsync(w => w.Code == code))
                return Results.Conflict(new { error = $"A warehouse with code {code} already exists in this company." });

            var warehouse = new Warehouse
            {
                CompanyId = tenant.CompanyId,
                Code = code,
                Name = name,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.Warehouses.Add(warehouse);
            db.AuditLogs.Add(Audit(tenant, "warehouse.created", "Warehouse", null, new { code, name }));
            await db.SaveChangesAsync();
            return Results.Created($"/api/warehouses/{warehouse.WarehouseId}", new { warehouse.WarehouseId, warehouse.Code, warehouse.Name });
        }).RequireAuthorization("ManageCatalog");

        app.MapPut("/api/warehouses/{warehouseId:int}", async (int warehouseId, WarehouseWriteRequest body, HttpContext http, WaselDbContext db) =>
        {
            var tenant = TenantContext.FromClaims(http.User);
            if (tenant is null) return Results.Unauthorized();
            db.TenantCompanyId = tenant.CompanyId;

            var warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.WarehouseId == warehouseId);
            if (warehouse is null) return Results.NotFound(new { error = "No warehouse with that id in this company." });

            var problem = ValidateWarehouse(body, out var code, out var name);
            if (problem is not null) return Results.BadRequest(new { error = problem });
            if (await db.Warehouses.AnyAsync(w => w.Code == code && w.WarehouseId != warehouseId))
                return Results.Conflict(new { error = $"Another warehouse already uses code {code}." });

            warehouse.Code = code;
            warehouse.Name = name;
            if (body.IsActive is not null) warehouse.IsActive = body.IsActive.Value;
            db.AuditLogs.Add(Audit(tenant, "warehouse.updated", "Warehouse", warehouseId, new { code, name, warehouse.IsActive }));
            await db.SaveChangesAsync();
            return Results.Ok(new { warehouse.WarehouseId, warehouse.Code, warehouse.Name, warehouse.IsActive });
        }).RequireAuthorization("ManageCatalog");
    }

    private static AuditLog Audit(TenantContext tenant, string eventType, string entity, long? id, object details) => new()
    {
        CompanyId = tenant.CompanyId,
        ActorType = ActorType.User,
        ActorUserId = tenant.UserId,
        EventType = eventType,
        EntityType = entity,
        EntityId = id,
        OccurredAt = DateTime.UtcNow,
        DetailsJson = System.Text.Json.JsonSerializer.Serialize(details)
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? ValidateProduct(ProductWriteRequest body, out string sku, out string name,
        out string unit, out short? leadTime)
    {
        sku = (body.Sku ?? string.Empty).Trim().ToUpperInvariant();
        name = (body.Name ?? string.Empty).Trim();
        unit = string.IsNullOrWhiteSpace(body.UnitOfMeasure) ? "piece" : body.UnitOfMeasure.Trim();
        leadTime = null;
        if (sku.Length is < 1 or > 50) return "A SKU is required, up to 50 characters.";
        if (name.Length is < 1 or > 200) return "A product name is required, up to 200 characters.";
        if (unit.Length > 30) return "The unit is too long, up to 30 characters.";
        if (body.LeadTimeDays is not null)
        {
            if (body.LeadTimeDays is < 0 or > 365) return "Lead time must be between 0 and 365 days.";
            leadTime = (short)body.LeadTimeDays.Value;
        }
        return null;
    }

    private static string? ValidateWarehouse(WarehouseWriteRequest body, out string code, out string name)
    {
        code = (body.Code ?? string.Empty).Trim().ToUpperInvariant();
        name = (body.Name ?? string.Empty).Trim();
        if (code.Length is < 2 or > 20) return "A warehouse code is required, 2 to 20 characters.";
        if (name.Length is < 2 or > 200) return "A warehouse name is required, 2 to 200 characters.";
        return null;
    }
}
