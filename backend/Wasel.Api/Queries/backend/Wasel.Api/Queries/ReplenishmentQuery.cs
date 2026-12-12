using Microsoft.EntityFrameworkCore;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Queries;

public sealed record ReplenishmentRow(
    string WarehouseCode,
    string WarehouseName,
    string Sku,
    string ProductName,
    string? Category,
    string? SupplierName,
    decimal OnHand,
    decimal OnOrder,
    decimal AvgDailySales,
    decimal DaysOfCover,
    int LeadTimeDays,
    decimal RecommendedQty,
    decimal UnitCost,
    decimal OrderValue,
    string Priority);

public sealed record ReplenishmentResult(
    DateTime AsOfDate,
    DateTime WindowStart,
    int WindowDays,
    int TargetCoverDays,
    string Rule,
    int ItemsToOrder,
    decimal TotalUnits,
    decimal TotalOrderValue,
    IReadOnlyList<ReplenishmentRow> Items);

/// <summary>
/// What to order, how much, and what it costs: target cover days x average daily sales, minus what is on
/// hand and already on order. Only pairs that fall short of the target produce a line. Quantity is rounded
/// up to whole units, because a product has one unit of measure (Q1).
/// </summary>
public sealed class ReplenishmentQuery
{
    public const string RuleText =
        "RecommendedQty = ceil(targetCoverDays x avgDailySales - QuantityOnHand - QuantityOnOrder), " +
        "never below zero. priority: urgent = cover <= lead time, soon = cover <= 1.5 x lead time, plan = rest.";

    private readonly WaselDbContext _db;

    public ReplenishmentQuery(WaselDbContext db) => _db = db;

    public async Task<ReplenishmentResult> RunAsync(int companyId, DateTime asOfDate, int windowDays = 92,
        int targetCoverDays = 30, int take = 50, CancellationToken ct = default)
    {
        var asOf = asOfDate.Date;
        var from = asOf.AddDays(-(windowDays - 1));
        var defaultLeadTime = await _db.Companies.AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => c.DefaultLeadTimeDays)
            .FirstOrDefaultAsync(ct) ?? 7;

        var sold = _db.SalesRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.RecordStatus == RecordStatus.Active
                        && r.SaleDate >= from && r.SaleDate <= asOf)
            .GroupBy(r => new { r.WarehouseId, r.ProductId })
            .Select(g => new { g.Key.WarehouseId, g.Key.ProductId, Units = g.Sum(x => x.Quantity) });

        var pairs = await (
            from s in _db.StockSnapshots.AsNoTracking()
            where s.CompanyId == companyId && s.RecordStatus == RecordStatus.Active && s.AsOfDate == asOf
            join w in _db.Warehouses.AsNoTracking()
                on new { s.CompanyId, s.WarehouseId } equals new { w.CompanyId, w.WarehouseId }
            join p in _db.Products.AsNoTracking()
                on new { s.CompanyId, s.ProductId } equals new { p.CompanyId, p.ProductId }
            join sd in sold on new { s.WarehouseId, s.ProductId } equals new { sd.WarehouseId, sd.ProductId }
                into salesGroup
            from sd in salesGroup.DefaultIfEmpty()
            select new
            {
                WarehouseCode = w.Code,
                WarehouseName = w.Name,
                p.Sku,
                ProductName = p.Name,
                p.Category,
                p.PreferredSupplierName,
                p.LeadTimeDays,
                UnitCost = s.UnitCost,
                OnHand = s.QuantityOnHand,
                OnOrder = s.QuantityOnOrder ?? 0m,
                Units = (decimal?)sd.Units ?? 0m
            }).ToListAsync(ct);

        var rows = new List<ReplenishmentRow>();
        foreach (var pair in pairs)
        {
            var avgDaily = pair.Units / windowDays;
            if (avgDaily <= 0m) continue;

            var leadTime = pair.LeadTimeDays ?? defaultLeadTime;
            var cover = Math.Round(pair.OnHand / avgDaily, 1);
            var shortfall = targetCoverDays * avgDaily - pair.OnHand - pair.OnOrder;
            if (shortfall <= 0m) continue;

            var recommended = Math.Ceiling(shortfall);
            var unitCost = pair.UnitCost ?? 0m;
            var priority = cover <= leadTime ? "urgent" : cover <= leadTime * 1.5m ? "soon" : "plan";

            rows.Add(new ReplenishmentRow(
                pair.WarehouseCode, pair.WarehouseName, pair.Sku, pair.ProductName, pair.Category,
                pair.PreferredSupplierName, Math.Round(pair.OnHand, 3), Math.Round(pair.OnOrder, 3),
                Math.Round(avgDaily, 3), cover, leadTime, recommended, Math.Round(unitCost, 4),
                Math.Round(recommended * unitCost, 2), priority));
        }

        var items = rows
            .OrderBy(r => r.Priority switch { "urgent" => 0, "soon" => 1, _ => 2 })
            .ThenByDescending(r => r.OrderValue)
            .Take(take)
            .ToList();

        return new ReplenishmentResult(asOf, from, windowDays, targetCoverDays, RuleText, rows.Count,
            Math.Round(rows.Sum(r => r.RecommendedQty), 3), Math.Round(rows.Sum(r => r.OrderValue), 2), items);
    }
}
