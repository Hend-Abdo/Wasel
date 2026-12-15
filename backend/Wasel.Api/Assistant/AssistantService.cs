using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wasel.Api.Queries;
using Wasel.Api.Data;
using Wasel.Api.Endpoints;
using Microsoft.EntityFrameworkCore;

namespace Wasel.Api.Assistant;

/// <summary>One callable tool: what it answers, and the parameters it takes.</summary>
public sealed record AssistantParameter(string Name, string Type, string Description);
public sealed record AssistantTool(string Name, string Description, IReadOnlyList<AssistantParameter> Parameters);

/// <summary>
/// What the assistant returns. The numbers always come from a tool that ran a query against the
/// database; the assistant only chooses the tool and writes the sentence around its result.
/// </summary>
public sealed record AssistantAnswer(
    string Question,
    string Tool,
    IReadOnlyList<string> ToolsUsed,
    string Answer,
    IReadOnlyList<string> Facts,
    object? Data,
    string Source,
    string Model,
    bool ModelUsed,
    string Provider,
    IReadOnlyList<string> Warnings);

/// <summary>
/// The tool layer for the Wasel assistant. Every figure in an answer comes from one of these tools,
/// which call the same queries the dashboard uses. With a model configured the model chooses the tool
/// and writes the explanation; with none, a deterministic router chooses and a template explains, so
/// the assistant still answers. Neither path computes a number outside the queries.
/// </summary>
public sealed class AssistantService
{
    private readonly StockHealthQuery _health;
    private readonly StockoutRiskQuery _risk;
    private readonly ReplenishmentQuery _replenishment;
    private readonly SlowMovingQuery _slowMoving;
    private readonly ExcessStockQuery _excess;
    private readonly LanguageModelClient _model;
    private readonly WaselDbContext _db;
    private readonly LanguageModelOptions _options;

    public AssistantService(StockHealthQuery health, StockoutRiskQuery risk, ReplenishmentQuery replenishment,
        SlowMovingQuery slowMoving, ExcessStockQuery excess, LanguageModelClient model,
        WaselDbContext db, LanguageModelOptions options)
    {
        _health = health;
        _risk = risk;
        _replenishment = replenishment;
        _slowMoving = slowMoving;
        _excess = excess;
        _model = model;
        _db = db;
        _options = options;
    }

    /// <summary>Which model, if any, is answering. "none - deterministic router" means no key is configured.</summary>
    public string ModelDescription => _model.Description;
    public bool ModelConfigured => _model.IsConfigured;
    public string Provider => _model.Description.Split('/')[0].Trim();

    public IReadOnlyList<AssistantTool> Tools { get; } = new[]
    {
        new AssistantTool("stock_health",
            "Units on hand, stock value, products below their minimum, products with no sale and days of cover, per warehouse, for one snapshot date.",
            new[]
            {
                new AssistantParameter("as_of", "string", "Snapshot date, yyyy-mm-dd. Omit for the latest snapshot."),
                new AssistantParameter("days", "integer", "Length of the sales window in days, 7 to 365.")
            }),
        new AssistantTool("stockout_risk",
            "Product and warehouse pairs that will run out before a replacement can arrive, banded out/critical/high/medium/ok, with days of cover and lead time.",
            new[]
            {
                new AssistantParameter("as_of", "string", "Snapshot date, yyyy-mm-dd. Omit for the latest snapshot."),
                new AssistantParameter("days", "integer", "Length of the sales window in days, 7 to 365.")
            }),
        new AssistantTool("replenishment",
            "What to order, how much and what it costs, at a target number of days of cover, with a priority per line.",
            new[]
            {
                new AssistantParameter("as_of", "string", "Snapshot date, yyyy-mm-dd. Omit for the latest snapshot."),
                new AssistantParameter("days", "integer", "Length of the sales window in days, 7 to 365."),
                new AssistantParameter("target_cover_days", "integer", "Days of cover the order should reach, 7 to 180. Default 30.")
            }),
        new AssistantTool("slow_moving",
            "Stock that is not selling: pairs with nothing sold in the window, or days of cover past the slow threshold, with the capital tied up in them.",
            new[]
            {
                new AssistantParameter("as_of", "string", "Snapshot date, yyyy-mm-dd. Omit for the latest snapshot."),
                new AssistantParameter("days", "integer", "Length of the sales window in days, 7 to 365."),
                new AssistantParameter("slow_cover_days", "integer", "Days of cover above which a pair counts as slow, 30 to 720. Default 180.")
            }),
        new AssistantTool("excess_stock",
            "Stock beyond what the sales rate justifies: units and their cost above a target number of days of cover.",
            new[]
            {
                new AssistantParameter("as_of", "string", "Snapshot date, yyyy-mm-dd. Omit for the latest snapshot."),
                new AssistantParameter("days", "integer", "Length of the sales window in days, 7 to 365."),
                new AssistantParameter("target_cover_days", "integer", "Days of cover above which stock counts as excess, 7 to 180. Default 90.")
            }),
        new AssistantTool("search_documents",
            "Search the supplier documents this company uploaded (price lists, contracts, delivery notes) and return the passages that answer the question, each with its file name and page. Use this only for what a document says; never for stock figures.",
            new[]
            {
                new AssistantParameter("query", "string", "What to look for in the documents, in the asker's own words."),
                new AssistantParameter("limit", "integer", "How many passages to return, 1 to 8. Default 4.")
            })
    };

    public async Task<AssistantAnswer> AskAsync(int companyId, DateTime asOf, int days, string question,
        int targetCoverDays = 30, IReadOnlyList<AssistantTurn>? history = null, CancellationToken ct = default)
    {
        if (_model.IsConfigured)
        {
            try
            {
                return await AskWithModelAsync(companyId, asOf, days, question, targetCoverDays, history ?? Array.Empty<AssistantTurn>(), ct);
            }
            catch (Exception ex)
            {
                // A provider that is down must not take the dashboard's answers with it: fall back to
                // the deterministic router and say that is what happened.
                var fallback = await RouteAsync(companyId, asOf, days, question, targetCoverDays, ct);
                return fallback with
                {
                    Model = $"model unavailable ({ex.GetType().Name}: {Trim(ex.Message)}); deterministic router used",
                    ModelUsed = false,
                    Warnings = new[] { "The language model could not be reached, so the rules engine answered instead." }
                };
            }
        }
        return await RouteAsync(companyId, asOf, days, question, targetCoverDays, ct);
    }

    private static string SystemPrompt(DateTime asOf, int days) =>
        "You are Wasel's inventory analyst for an Egyptian wholesale distributor. " +
        $"The default stock snapshot is {asOf:yyyy-MM-dd} and the default sales window is the last {days} days. " +
        "You answer only from the results of the tools you can call in this conversation.\n" +
        "Hard rules:\n" +
        "1. Every number you state must appear in a tool result. Never estimate, extrapolate, round from memory, or invent a figure, product, warehouse, supplier or date.\n" +
        "2. Never calculate a stock quantity, a days-of-cover figure, a reorder quantity or a cost yourself. If the number is not in a tool result, call the tool or say you do not have it.\n" +
        "3. If a tool returns no rows or the data is unavailable, say plainly that the data is not available and why, rather than filling the gap.\n" +
        "4. Never propose or confirm a purchase order, payment or supplier commitment as done. You may describe what the replenishment tool suggests; the decision belongs to a person.\n" +
        "5. Answer in the language the question was asked in: Egyptian Arabic if asked in Arabic, English if asked in English. Keep product names and SKUs exactly as the tool returned them.\n" +
        "6. Use the earlier turns for follow-ups ('and in Maadi?', 'why?', 'what about the second one') and keep the same subject.\n" +
        "7. Be brief and concrete: at most five sentences, then the key figures. Mention which tool answered.\n" +
        "7b. Write plain text. No markdown headings, no bold, no code ticks. A short line starting with \"- \" is fine for a list.\n" +
        "8. When the user asks why something is flagged, explain the rule with the actual figures the tool returned (units, daily sales, days of cover, lead time).";

    private async Task<AssistantAnswer> AskWithModelAsync(int companyId, DateTime asOf, int days, string question,
        int targetCoverDays, IReadOnlyList<AssistantTurn> history, CancellationToken ct)
    {
        AssistantAnswer? last = null;
        var calls = new List<string>();

        var completion = await _model.CompleteAsync(SystemPrompt(asOf, days), history, question, Tools,
            async (name, arguments) =>
            {
                var (answer, json) = await RunToolAsync(companyId, asOf, days, targetCoverDays, name, arguments, question, ct);
                if (answer is not null) last = answer;
                calls.Add(name);
                return json;
            }, ct);

        return new AssistantAnswer(
            question,
            completion.ToolsUsed.FirstOrDefault() ?? last?.Tool ?? "none",
            completion.ToolsUsed.Count > 0 ? completion.ToolsUsed : calls,
            completion.Text,
            last?.Facts ?? Array.Empty<string>(),
            last?.Data,
            last?.Source ?? "model",
            _model.Description,
            true,
            completion.Provider,
            Array.Empty<string>());
    }

    /// <summary>Runs one tool by name and returns both the answer object and the JSON the model sees.</summary>
    private async Task<(AssistantAnswer? Answer, string Json)> RunToolAsync(int companyId, DateTime asOf, int days,
        int targetCoverDays, string name, string arguments, string question, CancellationToken ct)
    {
        DateTime callAsOf = asOf;
        var callDays = days;
        var callTarget = targetCoverDays;
        var callSlow = 180;
        string? callQuery = null;
        var callLimit = 4;
        try
        {
            if (!string.IsNullOrWhiteSpace(arguments) && JsonNode.Parse(arguments) is JsonObject args)
            {
                if (args["as_of"]?.GetValue<string>() is { Length: > 0 } dateText &&
                    DateTime.TryParse(dateText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    callAsOf = parsed.Date;
                if (args["days"] is JsonNode d && int.TryParse(d.ToString(), out var dv))
                    callDays = Math.Clamp(dv, 7, 365);
                if (args["query"]?.GetValue<string>() is { Length: > 0 } queryText)
                    callQuery = queryText;
                if (args["limit"] is JsonNode lim && int.TryParse(lim.ToString(), out var limv))
                    callLimit = Math.Clamp(limv, 1, 8);
                if (args["target_cover_days"] is JsonNode t && int.TryParse(t.ToString(), out var tv))
                    callTarget = Math.Clamp(tv, 7, 180);
                if (args["slow_cover_days"] is JsonNode s && int.TryParse(s.ToString(), out var sv))
                    callSlow = Math.Clamp(sv, 30, 720);
            }
        }
        catch (JsonException)
        {
            // A malformed argument object falls back to the defaults rather than failing the question.
        }

        AssistantAnswer? answer = name switch
        {
            "stock_health" => await Health(companyId, callAsOf, callDays, question, ct),
            "stockout_risk" => await Risk(companyId, callAsOf, callDays, question, ct),
            "replenishment" => await Replenishment(companyId, callAsOf, callDays, callTarget, question, ct),
            "slow_moving" => await SlowMoving(companyId, callAsOf, callDays, callSlow, question, ct),
            "excess_stock" => await Excess(companyId, callAsOf, callDays, callTarget, question, ct),
            "search_documents" => await SearchDocuments(companyId, callQuery ?? question, callLimit, question, ct),
            _ => null
        };

        if (answer is null)
        {
            var error = new JsonObject
            {
                ["error"] = $"Unknown tool '{name}'.",
                ["available_tools"] = new JsonArray(Tools.Select(t => (JsonNode)t.Name).ToArray())
            };
            return (null, error.ToJsonString());
        }

        var payload = new JsonObject
        {
            ["tool"] = answer.Tool,
            ["as_of"] = callAsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["window_days"] = callDays,
            ["facts"] = new JsonArray(answer.Facts.Select(f => (JsonNode)f).ToArray()),
            ["rows"] = answer.Data is null ? new JsonArray() : JsonSerializer.SerializeToNode(answer.Data),
            ["source"] = answer.Source
        };
        return (answer, payload.ToJsonString());
    }

    private async Task<AssistantAnswer> RouteAsync(int companyId, DateTime asOf, int days, string question,
        int targetCoverDays, CancellationToken ct)
    {
        var answer = AssistantRouter.Choose(question ?? string.Empty) switch
        {
            "excess_stock" => await Excess(companyId, asOf, days, targetCoverDays * 3, question, ct),
            "slow_moving" => await SlowMoving(companyId, asOf, days, 180, question, ct),
            "replenishment" => await Replenishment(companyId, asOf, days, targetCoverDays, question, ct),
            "stockout_risk" => await Risk(companyId, asOf, days, question, ct),
            "stock_health" => await Health(companyId, asOf, days, question, ct),
            "search_documents" => await SearchDocuments(companyId, question, 4, question, ct),
            _ => await Overview(companyId, asOf, days, question, ct)
        };
        return answer with { ModelUsed = false, Provider = "rules", ToolsUsed = new[] { answer.Tool } };
    }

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
        return new AssistantAnswer(question, "stock_health", new[] { "stock_health" }, answer, facts,
            result.Warehouses.Select(w => new { w.WarehouseCode, w.WarehouseName, w.Products, w.UnitsOnHand, w.StockValue, w.BelowMinStock, w.NoSalesInWindow, w.DaysOfCover }),
            "StockHealthQuery over StockSnapshot and SalesRecord", _model.Description, false, "rules", Array.Empty<string>());
    }

    private async Task<AssistantAnswer> Risk(int companyId, DateTime asOf, int days, string question, CancellationToken ct)
    {
        var result = await _risk.RunAsync(companyId, asOf, days, 8, ct);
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
        return new AssistantAnswer(question, "stockout_risk", new[] { "stockout_risk" }, answer, facts,
            result.Items.Select(i => new { i.WarehouseName, i.Sku, i.ProductName, i.OnHand, i.AvgDailySales, i.DaysOfCover, i.LeadTimeDays, i.Risk }),
            "StockoutRiskQuery over StockSnapshot and SalesRecord", _model.Description, false, "rules", Array.Empty<string>());
    }

    private async Task<AssistantAnswer> Replenishment(int companyId, DateTime asOf, int days, int targetCoverDays, string question, CancellationToken ct)
    {
        var result = await _replenishment.RunAsync(companyId, asOf, days, targetCoverDays, 8, ct);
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
        return new AssistantAnswer(question, "replenishment", new[] { "replenishment" }, answer, facts,
            result.Items.Select(i => new { i.WarehouseName, i.Sku, i.ProductName, i.OnHand, i.AvgDailySales, i.DaysOfCover, i.RecommendedQty, i.OrderValue, i.Priority }),
            "ReplenishmentQuery over StockSnapshot and SalesRecord", _model.Description, false, "rules", Array.Empty<string>());
    }

    private async Task<AssistantAnswer> SlowMoving(int companyId, DateTime asOf, int days, int slowCoverDays, string question, CancellationToken ct)
    {
        var result = await _slowMoving.RunAsync(companyId, asOf, days, slowCoverDays, 8, ct);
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
        return new AssistantAnswer(question, "slow_moving", new[] { "slow_moving" }, answer, facts,
            result.Items.Select(i => new { i.WarehouseName, i.Sku, i.ProductName, i.OnHand, i.UnitsSoldInWindow, i.DaysOfCover, i.DaysSinceLastSale, i.Status, i.StockValue }),
            "SlowMovingQuery over StockSnapshot and SalesRecord", _model.Description, false, "rules", Array.Empty<string>());
    }

    /// <summary>
    /// Document search. Deliberately returns only retrieved passages, each with its file and page, and
    /// no stock figure: a document can never become the source of an inventory number.
    /// </summary>
    private async Task<AssistantAnswer> SearchDocuments(int companyId, string query, int limit, string question, CancellationToken ct)
    {
        var hits = await DocumentEndpoints.SearchAsync(_db, _options, companyId, query ?? question ?? string.Empty, limit, ct);
        if (hits.Count == 0)
        {
            var anyDocuments = await _db.SupplierDocuments.AsNoTracking().AnyAsync(d => d.CompanyId == companyId, ct);
            var message = anyDocuments
                ? "No passage in the uploaded documents answers that. Nothing is quoted here rather than guessing."
                : "No documents have been uploaded for this company yet, so there is nothing to quote. Upload a price list or a contract first.";
            return new AssistantAnswer(question, "search_documents", new[] { "search_documents" }, message,
                new[] { anyDocuments ? "no matching passage" : "no documents uploaded" },
                new { hits = Array.Empty<object>() },
                "document text (retrieved)", ModelDescription, false, "rules", Array.Empty<string>());
        }

        var semantic = hits[0].Semantic;
        var facts = hits.Select(h => $"{h.FileName}, page {h.PageNumber}: {Trim(h.Content)}").ToList();
        var lines = string.Join("\n", hits.Select(h => $"- {h.FileName}, page {h.PageNumber}: {Trim(h.Content)}"));
        var skipped = DocumentEndpoints.LastSkippedForModel;
        var mode = semantic ? "searched by meaning" : "searched by keyword";
        if (string.Equals(DocumentEndpoints.LastSearchBackend, "pgvector", StringComparison.Ordinal))
            mode += " through the vector index";
        if (skipped > 0)
            mode += $"; {skipped} passage(s) were embedded by a different model and were searched by keyword instead";
        var answerText = $"From the uploaded documents ({hits.Count} passage(s), {mode}):\n{lines}";
        return new AssistantAnswer(question, "search_documents", new[] { "search_documents" }, answerText, facts,
            new { semantic, hits = hits.Select(h => new { h.FileName, h.PageNumber, h.Content, h.Score }) },
            "document text (retrieved)", ModelDescription, false, "rules", Array.Empty<string>());
    }

    private async Task<AssistantAnswer> Excess(int companyId, DateTime asOf, int days, int targetCoverDays, string question, CancellationToken ct)
    {
        var result = await _excess.RunAsync(companyId, asOf, days, targetCoverDays, 8, ct);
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
        return new AssistantAnswer(question, "excess_stock", new[] { "excess_stock" }, answer, facts,
            result.Items.Select(i => new { i.WarehouseName, i.Sku, i.ProductName, i.OnHand, i.AvgDailySales, i.DaysOfCover, i.ExcessUnits, i.ExcessValue, i.Status }),
            "ExcessStockQuery over StockSnapshot and SalesRecord", _model.Description, false, "rules", Array.Empty<string>());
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
        var answer = $"I can answer from six tools: stock health, stockout risk, replenishment, slow-moving and excess stock. " +
                     $"For {asOf:yyyy-MM-dd}: {Num(health.Warehouses.Sum(w => w.UnitsOnHand))} units worth EGP {Num(health.Warehouses.Sum(w => w.StockValue))}, " +
                     $"{risk.CountsByRisk.GetValueOrDefault("out")} pairs out of stock and {risk.CountsByRisk.GetValueOrDefault("critical")} critical, " +
                     $"and {Num(replenishment.ItemsToOrder)} order lines worth EGP {Num(replenishment.TotalOrderValue)}. " +
                     $"Ask about stockouts, what to order, slow-moving or excess stock, or the stock value.";
        return new AssistantAnswer(question, "overview", new[] { "overview" }, answer, facts, null,
            "StockHealthQuery, StockoutRiskQuery and ReplenishmentQuery", _model.Description, false, "rules", Array.Empty<string>());
    }
}

/// <summary>
/// The rules that pick a tool when no model is configured. Kept apart from the queries so it can be
/// tested on its own, in English and in Arabic.
/// </summary>
public static class AssistantRouter
{
    public static string Choose(string question)
    {
        var text = (question ?? string.Empty).ToLowerInvariant();
        // Arabic questions are matched in the folded spelling (no diacritics, one alef, ta marbuta as
        // ha), so "أسعار" and "اسعار" reach the document tool the same way.
        var folded = Wasel.Api.Documents.TextSearch.Normalize(text);
        var wantsRisk = Contains(text, "run out", "stockout", "stock out", "risk", "critical", "نفاد", "ناقص", "تخلص", "هتخلص");
        var wantsOrder = Contains(text, "order", "replenish", "buy", "purchase", "أطلب", "اطلب", "طلب", "أشتري", "اشتري");
        var wantsValue = Contains(text, "value", "worth", "units", "on hand", "health", "مخزون", "قيمة");
        var wantsExcess = Contains(text, "excess", "overstock", "surplus", "too much", "زائد", "فائض", "زيادة");
        var wantsSlow = Contains(text, "slow", "dead", "not moving", "stale", "old stock", "بطيء", "بطيئة", "راكد", "راكدة");

        var wantsDocument = Contains(text, "document", "contract", "price list", "pricelist", "agreement", "supplier letter")
            || Contains(folded, "عقد", "قائمه اسعار", "اسعار", "مستند", "ورقه", "اتفاقيه", "غرامه", "توريد", "شروط", "بنود", "ملحق");
        if (wantsDocument) return "search_documents";
        if (wantsExcess) return "excess_stock";
        if (wantsSlow) return "slow_moving";
        if (wantsOrder && !wantsRisk) return "replenishment";
        if (wantsRisk) return "stockout_risk";
        if (wantsValue) return "stock_health";
        return "overview";
    }

    private static bool Contains(string text, params string[] words) => words.Any(text.Contains);
}
