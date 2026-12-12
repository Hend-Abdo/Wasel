using Microsoft.EntityFrameworkCore;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Queries;

public sealed record WarehouseStockHealth(
    string WarehouseCode,
    string WarehouseName,
    int Products,
    decimal UnitsOnHand,
    decimal StockValue,
    int BelowMinStock,
    int NoSalesInWindow,
    decimal DaysOfCover);

public sealed record StockHealthResult(
    DateTime AsOfDate,
    DateTime WindowStart,
    int WindowDays,
    IReadOnlyList<WarehouseStockHealth> Warehouses);

/// <summary>
/// Stock health for one snapshot date, per warehouse: how much is on hand, what it is worth, how many
/// products sit below the customer's own minimum, how many had no sale in the window, and how many days
/// the current stock would last at the window's rate of sale. Read only.
/// </summary>
public sealed class StockHealthQuery
{
    private readonly WaselDbContext _db;

    public StockHealthQuery(WaselDbContext db) => _db = db;

    public async Task<StockHealthResult> RunAsync(int companyId, DateTime asOfDate, int windowDays = 90,
        CancellationToken ct = default)
    {
        var asOf = asOfDate.Date;
        var from = asOf.AddDays(-(windowDays - 1));

        var stock = await _db.StockSnapshots.AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.RecordStatus == RecordStatus.Active && s.AsOfDate == asOf)
            .GroupBy(s => s.WarehouseId)
            .Select(g => new
            {
                WarehouseId = g.Key,
                Products = g.Count(),
                Units = g.Sum(x => x.QuantityOnHand),
                Value = g.Sum(x => x.QuantityOnHand * (x.UnitCost ?? 0m)),
                BelowMin = g.Count(x => x.MinStockQty != null && x.QuantityOnHand < x.MinStockQty)
            })
            .ToListAsync(ct);

        var sold = await _db.SalesRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.RecordStatus == RecordStatus.Active
                        && r.SaleDate >= from && r.SaleDate <= asOf)
            .GroupBy(r => r.WarehouseId)
            .Select(g => new { WarehouseId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToListAsync(ct);

        // Which stocked pairs had no sale in the window. The sales aggregation above stays in SQL; the
        // distinct pairs sold (a few thousand) and the stock pairs come back as two small lists and are
        // matched here. A correlated NOT EXISTS over the sales table was the slow part of this query.
        var soldPairs = await _db.SalesRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.RecordStatus == RecordStatus.Active
                        && r.SaleDate >= from && r.SaleDate <= asOf)
            .Select(r => new { r.WarehouseId, r.ProductId })
            .Distinct()
            .ToListAsync(ct);

        var soldKeys = soldPairs.Select(p => (p.WarehouseId, p.ProductId)).ToHashSet();

        var stockPairs = await _db.StockSnapshots.AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.RecordStatus == RecordStatus.Active && s.AsOfDate == asOf)
            .Select(s => new { s.WarehouseId, s.ProductId })
            .ToListAsync(ct);

        var quiet = stockPairs
            .Where(s => !soldKeys.Contains((s.WarehouseId, s.ProductId)))
            .GroupBy(s => s.WarehouseId)
            .Select(g => new { WarehouseId = g.Key, Count = g.Count() })
            .ToList();

        var warehouses = await _db.Warehouses.AsNoTracking()
            .Where(w => w.CompanyId == companyId)
            .OrderBy(w => w.Code)
            .ToListAsync(ct);

        var rows = warehouses
            .Where(w => stock.Any(s => s.WarehouseId == w.WarehouseId))
            .Select(w =>
            {
                var s = stock.First(x => x.WarehouseId == w.WarehouseId);
                var quantitySold = sold.FirstOrDefault(x => x.WarehouseId == w.WarehouseId)?.Quantity ?? 0m;
                var daysOfCover = quantitySold > 0
                    ? Math.Round(s.Units * windowDays / quantitySold, 1)
                    : 0m;
                return new WarehouseStockHealth(
                    w.Code,
                    w.Name,
                    s.Products,
                    Math.Round(s.Units, 3),
                    Math.Round(s.Value, 2),
                    s.BelowMin,
                    quiet.FirstOrDefault(x => x.WarehouseId == w.WarehouseId)?.Count ?? 0,
                    daysOfCover);
            })
            .ToList();

        return new StockHealthResult(asOf, from, windowDays, rows);
    }
}
