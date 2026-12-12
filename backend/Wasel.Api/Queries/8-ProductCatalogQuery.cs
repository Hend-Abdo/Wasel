using Microsoft.EntityFrameworkCore;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Queries;

/// <summary>One product with the stock and sales figures that make it readable at a glance.</summary>
public sealed record ProductListRow(
    int ProductId,
    string Sku,
    string Name,
    string? Category,
    string Unit,
    int? LeadTimeDays,
    string? SupplierName,
    decimal OnHand,
    decimal OnOrder,
    decimal StockValue,
    int BelowMinWarehouses,
    bool BelowMin,
    decimal UnitsSoldInWindow,
    decimal AvgDailySales,
    decimal? DaysOfCover,
    int Warehouses,
    DateTime? LastSaleDate,
    string Status);

public sealed record ProductListResult(
    DateTime AsOfDate,
    DateTime WindowStart,
    int WindowDays,
    int Total,
    int Page,
    int PageSize,
    int ProductsInCompany,
    IReadOnlyList<string> Categories,
    IReadOnlyList<WarehouseOption> Warehouses,
    IReadOnlyDictionary<string, int> CountsByStatus,
    IReadOnlyList<ProductListRow> Items);

public sealed record WarehouseOption(int WarehouseId, string Code, string Name);

public sealed record ProductStockRow(
    string WarehouseCode,
    string WarehouseName,
    decimal OnHand,
    decimal OnOrder,
    decimal? UnitCost,
    decimal? MinStockQty,
    bool BelowMin,
    decimal UnitsSoldInWindow,
    decimal AvgDailySales,
    decimal? DaysOfCover,
    DateTime? LastSaleDate);

public sealed record ProductDetailResult(
    int ProductId,
    string Sku,
    string Name,
    string? Category,
    string Unit,
    int? LeadTimeDays,
    string? SupplierName,
    DateTime AsOfDate,
    int WindowDays,
    decimal OnHand,
    decimal StockValue,
    decimal UnitsSoldInWindow,
    decimal AvgDailySales,
    decimal? DaysOfCover,
    string Status,
    IReadOnlyList<ProductStockRow> Warehouses);

/// <summary>
/// The inventory list behind the Inventory page: every product in the company with its stock on the
/// snapshot date, what sold in the window, days of cover and a status band, with search, filters,
/// sorting and paging. Every figure is aggregated from StockSnapshot and SalesRecord; nothing is cached
/// and nothing is invented. The aggregation runs in SQL and the small result set (one row per product)
/// is filtered and paged in memory so a status filter and a page count always agree.
/// </summary>
public sealed class ProductCatalogQuery
{
    private readonly WaselDbContext _db;

    public ProductCatalogQuery(WaselDbContext db) => _db = db;

    public async Task<ProductListResult> RunAsync(int companyId, DateTime asOfDate, int windowDays,
        string? search = null, string? category = null, int? warehouseId = null, string? status = null,
        string sort = "value", int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        var asOf = asOfDate.Date;
        var from = asOf.AddDays(-(windowDays - 1));

        var products = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.IsActive)
            .Select(p => new { p.ProductId, p.Sku, p.Name, p.Category, p.UnitOfMeasure, p.LeadTimeDays, p.PreferredSupplierName })
            .ToListAsync(ct);

        var stock = await _db.StockSnapshots.AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.RecordStatus == RecordStatus.Active && s.AsOfDate == asOf
                        && (warehouseId == null || s.WarehouseId == warehouseId))
            .Select(s => new { s.ProductId, s.WarehouseId, s.QuantityOnHand, s.QuantityOnOrder, s.UnitCost, s.MinStockQty })
            .ToListAsync(ct);

        var sales = await _db.SalesRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.RecordStatus == RecordStatus.Active
                        && r.SaleDate >= from && r.SaleDate <= asOf
                        && (warehouseId == null || r.WarehouseId == warehouseId))
            .GroupBy(r => r.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(x => x.Quantity), LastSale = g.Max(x => x.SaleDate) })
            .ToListAsync(ct);

        var stockByProduct = stock.GroupBy(s => s.ProductId).ToDictionary(g => g.Key, g => new
        {
            OnHand = g.Sum(x => x.QuantityOnHand),
            OnOrder = g.Sum(x => x.QuantityOnOrder ?? 0m),
            Value = g.Sum(x => x.QuantityOnHand * (x.UnitCost ?? 0m)),
            BelowCount = g.Count(x => x.MinStockQty != null && x.QuantityOnHand < x.MinStockQty),
            Below = g.Any(x => x.MinStockQty != null && x.QuantityOnHand < x.MinStockQty),
            Warehouses = g.Select(x => x.WarehouseId).Distinct().Count()
        });
        var salesByProduct = sales.ToDictionary(s => s.ProductId, s => s);

        var rows = new List<ProductListRow>(products.Count);
        foreach (var p in products)
        {
            stockByProduct.TryGetValue(p.ProductId, out var s);
            salesByProduct.TryGetValue(p.ProductId, out var sold);
            var onHand = s?.OnHand ?? 0m;
            var unitsSold = sold?.Quantity ?? 0m;
            var avgDaily = windowDays > 0 ? unitsSold / windowDays : 0m;
            decimal? cover = unitsSold > 0 ? Math.Round(onHand / avgDaily, 1) : null;
            var leadTime = p.LeadTimeDays ?? 7;
            // Order matters: a product that runs out before its lead time is critical whatever else is
            // true of it; "below minimum in one warehouse" only matters when nothing more urgent applies.
            var band = onHand <= 0 ? "out"
                : unitsSold > 0 && cover <= leadTime ? "critical"
                : (s?.Below ?? false) ? "below_min"
                : unitsSold <= 0 ? "no_sales"
                : cover > 90 ? "excess"
                : "healthy";
            rows.Add(new ProductListRow(p.ProductId, p.Sku, p.Name, p.Category, p.UnitOfMeasure, p.LeadTimeDays,
                p.PreferredSupplierName, onHand, s?.OnOrder ?? 0m, s?.Value ?? 0m, s?.BelowCount ?? 0, s?.Below ?? false,
                unitsSold, Math.Round(avgDaily, 2), cover, s?.Warehouses ?? 0, sold?.LastSale, band));
        }

        var counts = rows.GroupBy(r => r.Status).ToDictionary(g => g.Key, g => g.Count());

        IEnumerable<ProductListRow> filtered = rows;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            filtered = filtered.Where(r =>
                r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Sku.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (r.Category ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (r.SupplierName ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(category))
            filtered = filtered.Where(r => string.Equals(r.Category, category, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(status))
            filtered = filtered.Where(r => string.Equals(r.Status, status, StringComparison.OrdinalIgnoreCase));

        filtered = sort switch
        {
            "name" => filtered.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase),
            "sku" => filtered.OrderBy(r => r.Sku, StringComparer.OrdinalIgnoreCase),
            "onhand" => filtered.OrderByDescending(r => r.OnHand),
            "cover" => filtered.OrderBy(r => r.DaysOfCover ?? decimal.MaxValue),
            "sold" => filtered.OrderByDescending(r => r.UnitsSoldInWindow),
            _ => filtered.OrderByDescending(r => r.StockValue)
        };

        var list = filtered.ToList();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 5, 200);

        var warehouses = await _db.Warehouses.AsNoTracking()
            .Where(w => w.CompanyId == companyId && w.IsActive)
            .OrderBy(w => w.Code)
            .Select(w => new WarehouseOption(w.WarehouseId, w.Code, w.Name))
            .ToListAsync(ct);

        return new ProductListResult(asOf, from, windowDays, list.Count, page, pageSize, products.Count,
            products.Select(p => p.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!)
                .Distinct().OrderBy(c => c).ToList(),
            warehouses, counts,
            list.Skip((page - 1) * pageSize).Take(pageSize).ToList());
    }

    /// <summary>One product, broken down by warehouse, with the same figures as the list row.</summary>
    public async Task<ProductDetailResult?> DetailAsync(int companyId, int productId, DateTime asOfDate,
        int windowDays, CancellationToken ct = default)
    {
        var asOf = asOfDate.Date;
        var from = asOf.AddDays(-(windowDays - 1));
        var product = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.ProductId == productId)
            .Select(p => new { p.ProductId, p.Sku, p.Name, p.Category, p.UnitOfMeasure, p.LeadTimeDays, p.PreferredSupplierName })
            .FirstOrDefaultAsync(ct);
        if (product is null) return null;

        var stock = await _db.StockSnapshots.AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.ProductId == productId
                        && s.RecordStatus == RecordStatus.Active && s.AsOfDate == asOf)
            .Select(s => new { s.WarehouseId, s.QuantityOnHand, s.QuantityOnOrder, s.UnitCost, s.MinStockQty })
            .ToListAsync(ct);
        var sales = await _db.SalesRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.ProductId == productId
                        && r.RecordStatus == RecordStatus.Active && r.SaleDate >= from && r.SaleDate <= asOf)
            .GroupBy(r => r.WarehouseId)
            .Select(g => new { WarehouseId = g.Key, Quantity = g.Sum(x => x.Quantity), LastSale = g.Max(x => x.SaleDate) })
            .ToListAsync(ct);
        var warehouses = await _db.Warehouses.AsNoTracking()
            .Where(w => w.CompanyId == companyId)
            .ToDictionaryAsync(w => w.WarehouseId, w => w, ct);

        var rows = new List<ProductStockRow>();
        foreach (var s in stock.OrderByDescending(s => s.QuantityOnHand))
        {
            if (!warehouses.TryGetValue(s.WarehouseId, out var w)) continue;
            var sold = sales.FirstOrDefault(x => x.WarehouseId == s.WarehouseId);
            var units = sold?.Quantity ?? 0m;
            var avg = windowDays > 0 ? units / windowDays : 0m;
            rows.Add(new ProductStockRow(w.Code, w.Name, s.QuantityOnHand, s.QuantityOnOrder ?? 0m, s.UnitCost,
                s.MinStockQty, s.MinStockQty != null && s.QuantityOnHand < s.MinStockQty, units,
                Math.Round(avg, 2), units > 0 ? Math.Round(s.QuantityOnHand / avg, 1) : null, sold?.LastSale));
        }

        var onHandTotal = rows.Sum(r => r.OnHand);
        var soldTotal = rows.Sum(r => r.UnitsSoldInWindow);
        var avgDaily = windowDays > 0 ? soldTotal / windowDays : 0m;
        decimal? cover = soldTotal > 0 ? Math.Round(onHandTotal / avgDaily, 1) : null;
        var leadTime = product.LeadTimeDays ?? 7;
        var band = onHandTotal <= 0 ? "out"
            : soldTotal > 0 && cover <= leadTime ? "critical"
            : rows.Any(r => r.BelowMin) ? "below_min"
            : soldTotal <= 0 ? "no_sales"
            : cover > 90 ? "excess"
            : "healthy";

        return new ProductDetailResult(product.ProductId, product.Sku, product.Name, product.Category,
            product.UnitOfMeasure, product.LeadTimeDays, product.PreferredSupplierName, asOf, windowDays,
            onHandTotal, rows.Sum(r => r.OnHand * (r.UnitCost ?? 0m)), soldTotal, Math.Round(avgDaily, 2), cover,
            band, rows);
    }
}
