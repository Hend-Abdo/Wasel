using Microsoft.EntityFrameworkCore;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Queries;

public sealed record SlowMovingRow(
    string WarehouseCode,
    string WarehouseName,
    string Sku,
    string ProductName,
    string? Category,
    decimal OnHand,
    decimal UnitsSoldInWindow,
    decimal AvgDailySales,
    decimal? DaysOfCover,
    DateTime? LastSaleDate,
    int? DaysSinceLastSale,
    string Status,
    decimal StockValue);

public sealed record SlowMovingResult(
    DateTime AsOfDate,
    DateTime WindowStart,
    int WindowDays,
    int SlowCoverDays,
    string Rule,
    int PairsWithStock,
    IReadOnlyDictionary<string, int> CountsByStatus,
    decimal ValueInSlowItems,
    IReadOnlyList<SlowMovingRow> Items);

/// <summary>
/// What is not moving: stock that sits in a warehouse while almost nothing sells. A pair is slow when
/// its days of cover passes the slow threshold, and dead when nothing sold in the window at all. The
/// last sale date is read from the whole sales history, not just the window, so "last sold 40 days ago"
/// is a fact rather than a window artefact.
/// </summary>
public sealed class SlowMovingQuery
{
    public const string RuleText =
        "AvgDailySales = units sold in window / window days. DaysOfCover = QuantityOnHand / AvgDailySales. " +
        "no_sales = nothing sold in the window and stock on hand; slow = cover > slowCoverDays; " +
        "watch = cover > slowCoverDays / 1.5; moving = anything faster.";

    private readonly WaselDbContext _db;

    public SlowMovingQuery(WaselDbContext db) => _db = db;

    public async Task<SlowMovingResult> RunAsync(int companyId, DateTime asOfDate, int windowDays = 92,
        int slowCoverDays = 180, int take = 50, CancellationToken ct = default)
    {
        var asOf = asOfDate.Date;
        var from = asOf.AddDays(-(windowDays - 1));
        var watchCoverDays = (int)Math.Round(slowCoverDays / 1.5);

        var soldInWindow = _db.SalesRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.RecordStatus == RecordStatus.Active
                        && r.SaleDate >= from && r.SaleDate <= asOf)
            .GroupBy(r => new { r.WarehouseId, r.ProductId })
            .Select(g => new { g.Key.WarehouseId, g.Key.ProductId, Units = g.Sum(x => x.Quantity) });

        var lastSale = _db.SalesRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.RecordStatus == RecordStatus.Active)
            .GroupBy(r => new { r.WarehouseId, r.ProductId })
            .Select(g => new { g.Key.WarehouseId, g.Key.ProductId, Last = g.Max(x => x.SaleDate) });

        var pairs = await (
            from s in _db.StockSnapshots.AsNoTracking()
            where s.CompanyId == companyId && s.RecordStatus == RecordStatus.Active && s.AsOfDate == asOf
                  && s.QuantityOnHand > 0
            join w in _db.Warehouses.AsNoTracking()
                on new { s.CompanyId, s.WarehouseId } equals new { w.CompanyId, w.WarehouseId }
            join p in _db.Products.AsNoTracking()
                on new { s.CompanyId, s.ProductId } equals new { p.CompanyId, p.ProductId }
            join sd in soldInWindow on new { s.WarehouseId, s.ProductId } equals new { sd.WarehouseId, sd.ProductId }
                into salesGroup
            from sd in salesGroup.DefaultIfEmpty()
            join ls in lastSale on new { s.WarehouseId, s.ProductId } equals new { ls.WarehouseId, ls.ProductId }
                into lastGroup
            from ls in lastGroup.DefaultIfEmpty()
            select new
            {
                WarehouseCode = w.Code,
                WarehouseName = w.Name,
                p.Sku,
                ProductName = p.Name,
                p.Category,
                UnitCost = s.UnitCost,
                OnHand = s.QuantityOnHand,
                Units = (decimal?)sd.Units ?? 0m,
                Last = (DateTime?)ls.Last
            }).ToListAsync(ct);

        var counts = new Dictionary<string, int>
        {
            ["no_sales"] = 0, ["slow"] = 0, ["watch"] = 0, ["moving"] = 0
        };
        var rows = new List<SlowMovingRow>();
        var slowValue = 0m;

        foreach (var pair in pairs)
        {
            var avgDaily = Math.Round(pair.Units / windowDays, 3);
            decimal? cover = avgDaily > 0m ? Math.Round(pair.OnHand / avgDaily, 1) : null;
            string status;

            if (pair.Units <= 0m) status = "no_sales";
            else if (cover > slowCoverDays) status = "slow";
            else if (cover > watchCoverDays) status = "watch";
            else status = "moving";

            counts[status]++;

            var value = Math.Round(pair.OnHand * (pair.UnitCost ?? 0m), 2);
            if (status is "no_sales" or "slow") slowValue += value;

            int? daysSince = pair.Last is null ? null : (int)(asOf - pair.Last.Value.Date).TotalDays;

            rows.Add(new SlowMovingRow(
                pair.WarehouseCode, pair.WarehouseName, pair.Sku, pair.ProductName, pair.Category,
                Math.Round(pair.OnHand, 3), Math.Round(pair.Units, 3), avgDaily, cover,
                pair.Last?.Date, daysSince, status, value));
        }

        // Biggest holding first, whatever its status: a buyer starts with the money, not the label.
        var items = rows
            .Where(r => r.Status is "no_sales" or "slow" or "watch")
            .OrderByDescending(r => r.StockValue)
            .ThenBy(r => r.DaysOfCover ?? decimal.MaxValue)
            .Take(take)
            .ToList();

        return new SlowMovingResult(asOf, from, windowDays, slowCoverDays, RuleText, pairs.Count,
            counts, Math.Round(slowValue, 2), items);
    }
}

public sealed record ExcessStockRow(
    string WarehouseCode,
    string WarehouseName,
    string Sku,
    string ProductName,
    string? Category,
    decimal OnHand,
    decimal OnOrder,
    decimal UnitsSoldInWindow,
    decimal AvgDailySales,
    decimal DaysOfCover,
    decimal TargetCoverDays,
    decimal ExcessUnits,
    decimal UnitCost,
    decimal ExcessValue,
    string Status);

public sealed record ExcessStockResult(
    DateTime AsOfDate,
    DateTime WindowStart,
    int WindowDays,
    int TargetCoverDays,
    string Rule,
    int PairsWithStock,
    int PairsOverTarget,
    decimal TotalExcessUnits,
    decimal TotalExcessValue,
    IReadOnlyDictionary<string, int> CountsByStatus,
    IReadOnlyList<ExcessStockRow> Items);

/// <summary>
/// Where stock is beyond what the sales rate justifies: the units above the target cover are excess,
/// and their cost is money sitting on a shelf. Pairs that sold nothing in the window are left out on
/// purpose - they are the slow-moving report's business, and counting them here would count the same
/// shelf twice.
/// </summary>
public sealed class ExcessStockQuery
{
    public const string RuleText =
        "ExcessUnits = QuantityOnHand - targetCoverDays x AvgDailySales, counted only when positive. " +
        "Status: severe = cover > 3 x target; excess = cover > target. Pairs with no sales in the window are excluded (see slow-moving).";

    private readonly WaselDbContext _db;

    public ExcessStockQuery(WaselDbContext db) => _db = db;

    public async Task<ExcessStockResult> RunAsync(int companyId, DateTime asOfDate, int windowDays = 92,
        int targetCoverDays = 90, int take = 50, CancellationToken ct = default)
    {
        var asOf = asOfDate.Date;
        var from = asOf.AddDays(-(windowDays - 1));

        var sold = _db.SalesRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.RecordStatus == RecordStatus.Active
                        && r.SaleDate >= from && r.SaleDate <= asOf)
            .GroupBy(r => new { r.WarehouseId, r.ProductId })
            .Select(g => new { g.Key.WarehouseId, g.Key.ProductId, Units = g.Sum(x => x.Quantity) });

        var pairs = await (
            from s in _db.StockSnapshots.AsNoTracking()
            where s.CompanyId == companyId && s.RecordStatus == RecordStatus.Active && s.AsOfDate == asOf
                  && s.QuantityOnHand > 0
            join w in _db.Warehouses.AsNoTracking()
                on new { s.CompanyId, s.WarehouseId } equals new { w.CompanyId, w.WarehouseId }
            join p in _db.Products.AsNoTracking()
                on new { s.CompanyId, s.ProductId } equals new { p.CompanyId, p.ProductId }
            join sd in sold on new { s.WarehouseId, s.ProductId } equals new { sd.WarehouseId, sd.ProductId }
            select new
            {
                WarehouseCode = w.Code,
                WarehouseName = w.Name,
                p.Sku,
                ProductName = p.Name,
                p.Category,
                UnitCost = s.UnitCost,
                OnHand = s.QuantityOnHand,
                OnOrder = s.QuantityOnOrder ?? 0m,
                Units = (decimal?)sd.Units ?? 0m
            }).ToListAsync(ct);

        var counts = new Dictionary<string, int> { ["severe"] = 0, ["excess"] = 0 };
        var rows = new List<ExcessStockRow>();
        var totalUnits = 0m;
        var totalValue = 0m;

        foreach (var pair in pairs)
        {
            if (pair.Units <= 0m) continue;

            var avgDaily = pair.Units / windowDays;
            var cover = Math.Round(pair.OnHand / avgDaily, 1);
            if (cover <= targetCoverDays) continue;

            var excessUnits = Math.Round(pair.OnHand - targetCoverDays * avgDaily, 3);
            if (excessUnits <= 0m) continue;

            var status = cover > targetCoverDays * 3m ? "severe" : "excess";
            counts[status]++;

            var excessValue = Math.Round(excessUnits * (pair.UnitCost ?? 0m), 2);
            totalUnits += excessUnits;
            totalValue += excessValue;

            rows.Add(new ExcessStockRow(
                pair.WarehouseCode, pair.WarehouseName, pair.Sku, pair.ProductName, pair.Category,
                Math.Round(pair.OnHand, 3), Math.Round(pair.OnOrder, 3), Math.Round(pair.Units, 3),
                Math.Round(avgDaily, 3), cover, targetCoverDays, excessUnits,
                Math.Round(pair.UnitCost ?? 0m, 2), excessValue, status));
        }

        var items = rows
            .OrderByDescending(r => r.ExcessValue)
            .ThenByDescending(r => r.ExcessUnits)
            .Take(take)
            .ToList();

        return new ExcessStockResult(asOf, from, windowDays, targetCoverDays, RuleText, pairs.Count,
            counts["severe"] + counts["excess"], Math.Round(totalUnits, 3), Math.Round(totalValue, 2),
            counts, items);
    }
}
