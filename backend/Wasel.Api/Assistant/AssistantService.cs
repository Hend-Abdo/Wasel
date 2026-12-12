using System.Globalization;
using Wasel.Api.Queries;

namespace Wasel.Api.Assistant;

/// <summary>One callable tool: what it answers, and the parameters it takes.</summary>
public sealed record AssistantTool(string Name, string Description, IReadOnlyList<string> Parameters);

/// <summary>
/// What the assistant returns. The numbers always come from a tool that ran a query against the
/// database; the assistant only chooses the tool and writes the sentence around its result.
/// </summary>
public sealed record AssistantAnswer(
    string Question,
    string Tool,
    string Answer,
    IReadOnlyList<string> Facts,
    object? Data,
    string Source,
    string Model);

/// <summary>
/// The tool layer for the Wasel assistant. Every figure in an answer comes from one of these tools,
/// which call the same queries the dashboard uses. There is no model provider configured in this
/// build, so the tool choice is a deterministic keyword router; the tool definitions below are the
/// same ones a model would be given, and wiring a provider means sending them and accepting a tool
/// call back, not changing the tools or the numbers.
/// </summary>
public sealed class AssistantService
{
    private readonly StockHealthQuery _health;
    private readonly StockoutRiskQuery _risk;
    private readonly ReplenishmentQuery _replenishment;
    private readonly SlowMovingQuery _slowMoving;
    private readonly ExcessStockQuery _excess;
    private readonly LanguageModelClient _model;

    public AssistantService(StockHealthQuery health, StockoutRiskQuery risk, ReplenishmentQuery replenishment,
        SlowMovingQuery slowMoving, ExcessStockQuery excess, LanguageModelClient model)
    {
        _health = health;
        _risk = risk;
        _replenishment = replenishment;
        _slowMoving = slowMoving;
        _excess = excess;
        _model = model;
    }

    /// <summary>Which model, if any, is answering. "none - deterministic router" means no key is configured.</summary>
    public string ModelDescription => _model.Description;

    public IReadOnlyList<AssistantTool> Tools { get; } = new[]
    {
        new AssistantTool("stock_health",
            "Units on hand, stock value, products below their minimum and days of cover, per warehouse, for one snapshot date.",
            new[] { "as_of", "days" }),
        new AssistantTool("stockout_risk",
            "Product and warehouse pairs that will run out before a replacement can arrive, banded out/critical/high/medium/ok.",
            new[] { "as_of", "days" }),
        new AssistantTool("replenishment",
            "What to order, how much and what it costs, at a target number of days of cover.",
            new[] { "as_of", "days", "target_cover_days" }),
        new AssistantTool("slow_moving",
            "Stock that is not selling: pairs with nothing sold in the window, or days of cover past the slow threshold, with the capital tied up in them.",
            new[] { "as_of", "days", "slow_cover_days" }),
        new AssistantTool("excess_stock",
            "Stock beyond what the sales rate justifies: units and their cost above a target number of days of cover.",
            new[] { "as_of", "days", "target_cover_days" }),
    };

    public async Task<AssistantAnswer> AskAsync(int companyId, DateTime asOf, int days, string question,
        int targetCoverDays = 30, CancellationToken ct = default)
    {
        if (_model.IsConfigured)
        {
            try
            {
                return await AskWithModelAsync(companyId, asOf, days, question, targetCoverDays, ct);
            }
            catch (Exception ex)
            {
                // A provider that is down must not take the dashboard's answers with it: fall back to
                // the deterministic router and say that is what happened.
                var fallback = await RouteAsync(companyId, asOf, days, question, targetCoverDays, ct);
                return fallback with
                {
                    Model = $"model unavailable ({ex.GetType().Name}: {Trim(ex.Message)}); deterministic router used",
                    Facts = fallback.Facts
                };
            }
        }
        return await RouteAsync(companyId, asOf, days, question, targetCoverDays, ct);
    }

    private async Task<AssistantAnswer> AskWithModelAsync(int companyId, DateTime asOf, int days, string question,
        int targetCoverDays, CancellationToken ct)
    {
        AssistantAnswer? used = null;
        var system =
            "You are Wasel's inventory analyst for an Egyptian wholesale distributor. " +
            $"The stock snapshot is {asOf:yyyy-MM-dd} and the sales window is the last {days} days. " +
            "Rules you must follow: every number you state must come from a tool result in this conversation. " +
            "Never estimate, round from memory, or invent a figure, a product or a warehouse. " +
            "If a tool returns nothing for a question, say so. Answer in at most four sentences, in the " +
            "language the question was asked in, and mention the tool you used.";

        var completion = await _model.CompleteAsync(system, question, Tools, async (name, arguments) =>
        {
            used = name switch
            {
                "stock_health" => await Health(companyId, asOf, days, question, ct),
                "stockout_risk" => await Risk(companyId, asOf, days, question, ct),
                "replenishment" => await Replenishment(companyId, asOf, days, targetCoverDays, question, ct),
                "slow_moving" => await SlowMoving(companyId, asOf, days, question, ct),
                "excess_stock" => await Excess(companyId, asOf, days, targetCoverDays, question, ct),
                _ => await Overview(companyId, asOf, days, question, ct)
            };
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                answer = used.Answer,
                facts = used.Facts,
                data = used.Data
            });
        }, ct);

        return new AssistantAnswer(question, completion.ToolsUsed.FirstOrDefault() ?? used?.Tool ?? "none",
            completion.Text, used?.Facts ?? Array.Empty<string>(), used?.Data, used?.Source ?? "model",
            _model.Description);
    }

    private async Task<AssistantAnswer> RouteAsync(int companyId, DateTime asOf, int days, string question,
        int targetCoverDays, CancellationToken ct)
    {
        var text = (question ?? string.Empty).ToLowerInvariant();
        var wantsRisk = Contains(text, "run out", "stockout", "stock out", "risk", "critical", "نفاد", "ناقص");
        var wantsOrder = Contains(text, "order", "replenish", "buy", "purchase", "أطلب", "طلب", "أشتري");
        var wantsValue = Contains(text, "value", "worth", "units", "on hand", "health", "مخزون", "قيمة");
        var wantsSlow = Contains(text, "slow", "dead", "not moving", "stale", "old stock", "overstock", "excess",
            "surplus", "بطيء", "بطيئة", "راكد", "راكدة", "زائد", "فائض");
        var wantsExcess = Contains(text, "excess", "overstock", "surplus", "too much", "زائد", "فائض", "زيادة");

        if (wantsExcess)
            return await Excess(companyId, asOf, days, targetCoverDays, question, ct);
        if (wantsSlow)
            return await SlowMoving(companyId, asOf, days, question, ct);
        if (wantsOrder && !wantsRisk)
            return await Replenishment(companyId, asOf, days, targetCoverDays, question, ct);
        if (wantsRisk)
            return await Risk(companyId, asOf, days, question, ct);
        if (wantsValue)
            return await Health(companyId, asOf, days, question, ct);
        return await Overview(companyId, asOf, days, question, ct);
    }

    private static bool Contains(string text, params string[] words) => words.Any(text.Contains);

    private static string Trim(string value) => value.Length <= 120 ? value : value[..120] + "…";

    private static string Num(decimal value, int digits = 0)
        => value.ToString(digits == 0 ? "N0" : "N" + digits, CultureInfo.InvariantCulture);

    private async Task<AssistantAnswer> Health(int companyId, DateTime asOf, int days, string question, CancellationToken ct)
    {
        var result = await _health.RunAsync(companyId, asOf, days, ct);
        var units = result.Warehouses.Sum(w => w.UnitsOnHand);
        var value = result.Warehouses.Sum(w => w.StockValue);
        var below = result.Warehouses.Sum(w => w.BelowMinStock);
        var quiet = result.Warehouses.Sum(w => w.NoSalesInWindow);
        var facts = new List<string>
        {
            $"{Num(units)} units on hand across {result.Warehouses.Count} warehouses",
            $"stock value EGP {Num(value)}",
            $"{Num(below)} product/warehouse pairs below their minimum",
            $"{Num(quiet)} with no sale in the last {result.WindowDays} days",
        };
        var answer = $"On {result.AsOfDate:yyyy-MM-dd} the company holds {Num(units)} units worth EGP {Num(value)}. " +
                     $"{Num(below)} pairs sit below their minimum and {Num(quiet)} had no sale in the {result.WindowDays}-day window.";
        return new AssistantAnswer(question, "stock_health", answer, facts,
            result.Warehouses.Select(w => new { w.WarehouseCode, w.WarehouseName, w.UnitsOnHand, w.StockValue, w.BelowMinStock, w.DaysOfCover }),
            "StockHealthQuery over StockSnapshot and SalesRecord", _model.Description);
    }

    private async Task<AssistantAnswer> Risk(int companyId, DateTime asOf, int days, string question, CancellationToken ct)
    {
        var result = await _risk.RunAsync(companyId, asOf, days, 5, ct);
        var top = result.Items.FirstOrDefault();
        var facts = new List<string>
        {
            $"{result.CountsByRisk.GetValueOrDefault("out")} pairs out of stock",
            $"{result.CountsByRisk.GetValueOrDefault("critical")} critical, {result.CountsByRisk.GetValueOrDefault("high")} high risk",
            $"EGP {Num(result.StockValueInCriticalItems)} of stock in those items",
        };
        var answer = top is null
            ? $"No pair runs out before its lead time on {result.AsOfDate:yyyy-MM-dd}."
            : $"The closest to running out is {top.ProductName} ({top.Sku}) at {top.WarehouseName}: " +
              $"{Num(top.OnHand)} units on hand, about {Num(top.DaysOfCover, 1)} days at the recent sales rate, against a {top.LeadTimeDays}-day lead time. " +
              $"Across the snapshot, {result.CountsByRisk.GetValueOrDefault("out")} pairs are out of stock and " +
              $"{result.CountsByRisk.GetValueOrDefault("critical")} are critical, holding EGP {Num(result.StockValueInCriticalItems)} of stock.";
        return new AssistantAnswer(question, "stockout_risk", answer, facts,
            result.Items.Select(i => new { i.WarehouseName, i.Sku, i.ProductName, i.OnHand, i.DaysOfCover, i.LeadTimeDays, i.Risk }),
            "StockoutRiskQuery over StockSnapshot and SalesRecord", _model.Description);
    }

    private async Task<AssistantAnswer> Replenishment(int companyId, DateTime asOf, int days, int targetCoverDays, string question, CancellationToken ct)
    {
        var result = await _replenishment.RunAsync(companyId, asOf, days, targetCoverDays, 5, ct);
        var top = result.Items.FirstOrDefault();
        var facts = new List<string>
        {
            $"{Num(result.ItemsToOrder)} order lines",
            $"{Num(result.TotalUnits)} units",
            $"EGP {Num(result.TotalOrderValue)} at {result.TargetCoverDays} days of target cover",
        };
        var answer = top is null
            ? $"Nothing needs ordering to reach {result.TargetCoverDays} days of cover on {result.AsOfDate:yyyy-MM-dd}."
            : $"To reach {result.TargetCoverDays} days of cover you would order {Num(result.ItemsToOrder)} lines, " +
              $"{Num(result.TotalUnits)} units, EGP {Num(result.TotalOrderValue)}. The first line is " +
              $"{top.ProductName} ({top.Sku}) at {top.WarehouseName}: {Num(top.RecommendedQty)} units, " +
              $"EGP {Num(top.OrderValue)}, priority {top.Priority}.";
        return new AssistantAnswer(question, "replenishment", answer, facts,
            result.Items.Select(i => new { i.WarehouseName, i.Sku, i.ProductName, i.RecommendedQty, i.OrderValue, i.Priority }),
            "ReplenishmentQuery over StockSnapshot and SalesRecord", _model.Description);
    }

    private async Task<AssistantAnswer> SlowMoving(int companyId, DateTime asOf, int days, string question, CancellationToken ct)
    {
        var result = await _slowMoving.RunAsync(companyId, asOf, days, 180, 5, ct);
        var top = result.Items.FirstOrDefault();
        var facts = new List<string>
        {
            $"{Num(result.CountsByStatus.GetValueOrDefault("no_sales"))} pairs with no sale in the last {result.WindowDays} days",
            $"{Num(result.CountsByStatus.GetValueOrDefault("slow"))} slow (cover over {result.SlowCoverDays} days), {Num(result.CountsByStatus.GetValueOrDefault("watch"))} on watch",
            $"EGP {Num(result.ValueInSlowItems)} of stock in the no-sale and slow pairs",
        };
        var answer = top is null
            ? $"Nothing is sitting still on {result.AsOfDate:yyyy-MM-dd}: every pair with stock sold in the last {result.WindowDays} days and is inside {result.SlowCoverDays} days of cover."
            : $"{Num(result.CountsByStatus.GetValueOrDefault("no_sales"))} pairs sold nothing in the last {result.WindowDays} days and " +
              $"{Num(result.CountsByStatus.GetValueOrDefault("slow"))} more sit past {result.SlowCoverDays} days of cover, holding EGP {Num(result.ValueInSlowItems)} of stock. " +
              $"The largest holding is {top.ProductName} ({top.Sku}) at {top.WarehouseName}: {Num(top.OnHand)} units worth EGP {Num(top.StockValue)}" +
              (top.DaysSinceLastSale is null ? ", never sold in the recorded period." : $", last sold {top.DaysSinceLastSale} days before the snapshot.");
        return new AssistantAnswer(question, "slow_moving", answer, facts,
            result.Items.Select(i => new { i.WarehouseName, i.Sku, i.ProductName, i.OnHand, i.UnitsSoldInWindow, i.DaysOfCover, i.DaysSinceLastSale, i.Status, i.StockValue }),
            "SlowMovingQuery over StockSnapshot and SalesRecord", _model.Description);
    }

    private async Task<AssistantAnswer> Excess(int companyId, DateTime asOf, int days, int targetCoverDays, string question, CancellationToken ct)
    {
        var result = await _excess.RunAsync(companyId, asOf, days, targetCoverDays * 3, 5, ct);
        var top = result.Items.FirstOrDefault();
        var facts = new List<string>
        {
            $"{Num(result.PairsOverTarget)} pairs above {result.TargetCoverDays} days of cover",
            $"{Num(result.TotalExcessUnits)} excess units",
            $"EGP {Num(result.TotalExcessValue)} tied up in them",
        };
        var answer = top is null
            ? $"No pair holds more than {result.TargetCoverDays} days of cover on {result.AsOfDate:yyyy-MM-dd}."
            : $"{Num(result.PairsOverTarget)} pairs hold more than {result.TargetCoverDays} days of cover: {Num(result.TotalExcessUnits)} units " +
              $"beyond what the sales rate needs, worth EGP {Num(result.TotalExcessValue)}. The largest is {top.ProductName} ({top.Sku}) at {top.WarehouseName}: " +
              $"{Num(top.OnHand)} units on hand, {Num(top.DaysOfCover, 1)} days of cover, {Num(top.ExcessUnits)} units and EGP {Num(top.ExcessValue)} above target.";
        return new AssistantAnswer(question, "excess_stock", answer, facts,
            result.Items.Select(i => new { i.WarehouseName, i.Sku, i.ProductName, i.OnHand, i.DaysOfCover, i.ExcessUnits, i.ExcessValue, i.Status }),
            "ExcessStockQuery over StockSnapshot and SalesRecord", _model.Description);
    }

    private async Task<AssistantAnswer> Overview(int companyId, DateTime asOf, int days, string question, CancellationToken ct)
    {
        var health = await _health.RunAsync(companyId, asOf, days, ct);
        var risk = await _risk.RunAsync(companyId, asOf, days, 1, ct);
        var replenishment = await _replenishment.RunAsync(companyId, asOf, days, 30, 1, ct);
        var facts = new List<string>
        {
            $"{Num(health.Warehouses.Sum(w => w.UnitsOnHand))} units, EGP {Num(health.Warehouses.Sum(w => w.StockValue))}",
            $"{risk.CountsByRisk.GetValueOrDefault("out")} out of stock, {risk.CountsByRisk.GetValueOrDefault("critical")} critical",
            $"{Num(replenishment.ItemsToOrder)} order lines worth EGP {Num(replenishment.TotalOrderValue)}",
        };
        var answer = $"I can answer from five tools: stock health, stockout risk, replenishment, slow-moving and excess stock. " +
                     $"For {asOf:yyyy-MM-dd}: {Num(health.Warehouses.Sum(w => w.UnitsOnHand))} units worth EGP {Num(health.Warehouses.Sum(w => w.StockValue))}, " +
                     $"{risk.CountsByRisk.GetValueOrDefault("out")} pairs out of stock and {risk.CountsByRisk.GetValueOrDefault("critical")} critical, " +
                     $"and {Num(replenishment.ItemsToOrder)} order lines worth EGP {Num(replenishment.TotalOrderValue)}. " +
                     $"Ask about stockouts, what to order, slow-moving or excess stock, or the stock value.";
        return new AssistantAnswer(question, "overview", answer, facts, null,
            "StockHealthQuery, StockoutRiskQuery and ReplenishmentQuery", _model.Description);
    }
}
