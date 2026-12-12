using Microsoft.EntityFrameworkCore;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Queries;

public sealed record StockoutRiskRow(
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
    int LeadTimeDays,
    string Risk,
    decimal StockValue);

public sealed record StockoutRiskResult(
    DateTime AsOfDate,
    DateTime WindowStart,
    int WindowDays,
    string Rule,
    int PairsWithStock,
    int PairsWithSales,
    IReadOnlyDictionary<string, int> CountsByRisk,
    decimal StockValueInCriticalItems,
    IReadOnlyList<StockoutRiskRow> Items);

/// <summary>
/// Which product in which warehouse runs out before a replacement can arrive. One row per (warehouse,
/// product) that has stock on the snapshot date: units sold in the window come from a grouped SQL sum,
/// days of cover is on-hand divided by the window's average daily sale, and the lead time is the
/// product's own lead time with the company default as the fallback.
/// </summary>
public sealed class StockoutRiskQuery
{
    public const string RuleText =
        "DaysOfCover = QuantityOnHand / (units sold in window / window days). " +
        "out = nothing on hand; critical = cover <= lead time; high = cover <= 1.5 x lead time; " +
        "medium = cover <= 2 x lead time; ok = more cover than that.";

    private readonly WaselDbContext _db;

    public StockoutRiskQuery(WaselDbContext db) => _db = db;

    public async Task<StockoutRiskResult> RunAsync(int companyId, DateTime asOfDate, int windowDays = 92,
        int take = 50, CancellationToken ct = default)
    {
        var asOf = asOfDate.Date;
        var from = asOf.AddDays(-(windowDays - 1));
        var defaultLeadTime = await _db.Companies.AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => c.DefaultLeadTimeDays)
            .FirstOrDefaultAsync(ct) ?? 7;

        // The heavy part: 100k+ sales lines grouped per warehouse and product inside the database.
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
                p.LeadTimeDays,
                UnitCost = s.UnitCost,
                OnHand = s.QuantityOnHand,
                OnOrder = s.QuantityOnOrder ?? 0m,
                Units = (decimal?)sd.Units ?? 0m
            }).ToListAsync(ct);

        var counts = new Dictionary<string, int>
        {
            ["out"] = 0, ["critical"] = 0, ["high"] = 0, ["medium"] = 0, ["ok"] = 0, ["no_sales"] = 0
        };
        var rows = new List<StockoutRiskRow>();
        var criticalValue = 0m;

        foreach (var pair in pairs)
        {
            var leadTime = pair.LeadTimeDays ?? defaultLeadTime;
            var avgDaily = pair.Units / windowDays;
            decimal cover;
            string risk;

            if (avgDaily <= 0m)
            {
                counts["no_sales"]++;
                cover = 0m;
                risk = "no_sales";
            }
            else
            {
                cover = Math.Round(pair.OnHand / avgDaily, 1);
                risk = pair.OnHand <= 0m ? "out"
                    : cover <= leadTime ? "critical"
                    : cover <= leadTime * 1.5m ? "high"
                    : cover <= leadTime * 2m ? "medium"
                    : "ok";
                counts[risk]++;
            }

            var value = Math.Round(pair.OnHand * (pair.UnitCost ?? 0m), 2);
            if (risk is "out" or "critical" or "high") criticalValue += value;

            rows.Add(new StockoutRiskRow(
                pair.WarehouseCode, pair.WarehouseName, pair.Sku, pair.ProductName, pair.Category,
                Math.Round(pair.OnHand, 3), Math.Round(pair.OnOrder, 3), Math.Round(pair.Units, 3),
                Math.Round(avgDaily, 3), cover, leadTime, risk, value));
        }

        var items = rows
            .Where(r => r.Risk is "out" or "critical" or "high")
            .OrderBy(r => r.Risk switch { "out" => 0, "critical" => 1, _ => 2 })
            .ThenBy(r => r.DaysOfCover)
            .ThenByDescending(r => r.UnitsSoldInWindow)
            .Take(take)
            .ToList();

        return new StockoutRiskResult(asOf, from, windowDays, RuleText, pairs.Count,
            pairs.Where(x => x.Units > 0m).Count(), counts, Math.Round(criticalValue, 2), items);
    }
}
