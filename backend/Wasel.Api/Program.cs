using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Wasel.Api.Data;
using Wasel.Api.Import;
using Wasel.Api.Assistant;
using Wasel.Api.Queries;
using Wasel.Api.Domain;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins("http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod());
});

// Two providers, one model. PostgreSQL is the engine this build is proven on and the default;
// SQL Server stays available for a laptop with LocalDB. The connection string comes from
// configuration or the environment, so the machine and a hosted instance differ by one value.
var provider = Environment.GetEnvironmentVariable("WASEL_PROVIDER")
    ?? builder.Configuration.GetValue("Database:Provider", "Postgres")
    ?? "Postgres";
var connectionString = Environment.GetEnvironmentVariable("WASEL_CONNECTION")
    ?? builder.Configuration.GetConnectionString("Wasel")
    ?? "Host=localhost;Port=5432;Database=wasel;Username=wasel;Password=wasel";

builder.Services.AddDbContext<WaselDbContext>(options =>
{
    if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        options.UseSqlServer(connectionString);
    else
        options.UseNpgsql(connectionString);
});
builder.Services.AddScoped<ImportService>();
builder.Services.AddScoped<StockHealthQuery>();
builder.Services.AddScoped<StockoutRiskQuery>();
builder.Services.AddScoped<ReplenishmentQuery>();
builder.Services.AddScoped<SlowMovingQuery>();
builder.Services.AddScoped<ExcessStockQuery>();
builder.Services.AddScoped<AssistantService>();
// The model is optional. With no key, AssistantService uses its deterministic router.
var assistantOptions = builder.Configuration.GetSection("Assistant").Get<Wasel.Api.Assistant.LanguageModelOptions>()
    ?? new Wasel.Api.Assistant.LanguageModelOptions();
assistantOptions.ApiKey ??= Environment.GetEnvironmentVariable("WASEL_LLM_API_KEY");
assistantOptions.BaseUrl ??= Environment.GetEnvironmentVariable("WASEL_LLM_BASE_URL");
assistantOptions.Model ??= Environment.GetEnvironmentVariable("WASEL_LLM_MODEL");
builder.Services.AddSingleton(assistantOptions);
builder.Services.AddHttpClient<Wasel.Api.Assistant.LanguageModelClient>((sp, client) =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

var app = builder.Build();

// Import mode: "dotnet run -- import --stock stock.csv --sales sales.csv".
// Same binary, no web server, so the loader is proven against the same schema the API uses.
if (args.Length > 0 && string.Equals(args[0], "import", StringComparison.OrdinalIgnoreCase))
    return await ImportCli.RunAsync(app.Services, args);

app.UseCors("Frontend");
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/api/health", async (WaselDbContext db) =>
{
    var canConnect = await db.Database.CanConnectAsync();
    return Results.Ok(new
    {
        status = "ok",
        application = "Wasel API",
        version = "0.3.0",
        provider = db.Database.ProviderName,
        databaseReachable = canConnect,
        note = "Reads the Wasel database. Endpoints: /api/imports, /api/stock-health, /api/stockout-risk, /api/replenishment, /api/slow-moving, /api/excess-stock."
    });
});

// Authentication is not wired yet (Q15), so the demo tenant is a configuration value rather than a claim.
// It is never read from the request body or the URL.
var demoCompanyId = app.Configuration.GetValue("Wasel:DemoCompanyId", 1);

app.MapGet("/api/imports", async (WaselDbContext db) =>
{
    db.TenantCompanyId = demoCompanyId;
    var batches = await db.ImportBatches
        .OrderByDescending(b => b.UploadedAt)
        .Select(b => new
        {
            b.ImportBatchId,
            ImportType = b.ImportType.ToString(),
            b.FileName,
            Status = b.Status.ToString(),
            b.TotalRows,
            b.ValidRows,
            b.WarningRows,
            b.ErrorRows,
            b.PeriodStart,
            b.PeriodEnd,
            b.UploadedAt,
            b.CommittedAt
        })
        .ToListAsync();
    return Results.Ok(batches);
});

app.MapGet("/api/stock-health", async (WaselDbContext db, StockHealthQuery query, DateTime? asOf, int? days) =>
{
    db.TenantCompanyId = demoCompanyId;
    var date = asOf ?? await LatestAsOfDate(db, demoCompanyId);
    var result = await query.RunAsync(demoCompanyId, date, days ?? 90);
    return Results.Ok(result);
});

app.MapGet("/api/stockout-risk", async (WaselDbContext db, StockoutRiskQuery query, DateTime? asOf, int? days, int? take) =>
{
    db.TenantCompanyId = demoCompanyId;
    var date = asOf ?? await LatestAsOfDate(db, demoCompanyId);
    var result = await query.RunAsync(demoCompanyId, date, days ?? 92, take ?? 50);
    return Results.Ok(result);
});

app.MapGet("/api/replenishment", async (WaselDbContext db, ReplenishmentQuery query, DateTime? asOf, int? days,
    int? targetCoverDays, int? take) =>
{
    db.TenantCompanyId = demoCompanyId;
    var date = asOf ?? await LatestAsOfDate(db, demoCompanyId);
    var result = await query.RunAsync(demoCompanyId, date, days ?? 92, targetCoverDays ?? 30, take ?? 50);
    return Results.Ok(result);
});

app.MapGet("/api/slow-moving", async (WaselDbContext db, SlowMovingQuery query, DateTime? asOf, int? days,
    int? slowCoverDays, int? take) =>
{
    db.TenantCompanyId = demoCompanyId;
    var date = asOf ?? await LatestAsOfDate(db, demoCompanyId);
    var result = await query.RunAsync(demoCompanyId, date, days ?? 92, slowCoverDays ?? 180, take ?? 50);
    return Results.Ok(result);
});

app.MapGet("/api/excess-stock", async (WaselDbContext db, ExcessStockQuery query, DateTime? asOf, int? days,
    int? targetCoverDays, int? take) =>
{
    db.TenantCompanyId = demoCompanyId;
    var date = asOf ?? await LatestAsOfDate(db, demoCompanyId);
    var result = await query.RunAsync(demoCompanyId, date, days ?? 92, targetCoverDays ?? 90, take ?? 50);
    return Results.Ok(result);
});

// ---------------------------------------------------------------------------------------------
// The assistant. It answers only from the tools below, which run the same queries the dashboard
// uses; no figure in an answer is written by a model. No model provider is configured in this build,
// so tool choice is a deterministic router - see AssistantService.
// ---------------------------------------------------------------------------------------------

app.MapGet("/api/assistant/status", (AssistantService assistant) => Results.Ok(new
{
    model = assistant.ModelDescription,
    configured = assistant.ModelDescription != "none - deterministic router",
    hint = "Set Assistant:ApiKey / Assistant:BaseUrl / Assistant:Model, or WASEL_LLM_API_KEY / WASEL_LLM_BASE_URL / WASEL_LLM_MODEL."
}));

app.MapGet("/api/assistant/tools", (AssistantService assistant) => Results.Ok(new
{
    model = assistant.ModelDescription,
    note = "Each tool runs a query against the database. A model, when configured, would choose among these tools and explain their results.",
    tools = assistant.Tools
}));

app.MapPost("/api/assistant/ask", async (AssistantQuestion body, WaselDbContext db, AssistantService assistant,
    DateTime? asOf, int? days, int? targetCoverDays) =>
{
    db.TenantCompanyId = demoCompanyId;
    if (string.IsNullOrWhiteSpace(body.Question))
        return Results.BadRequest(new { error = "Ask a question about stock health, stockout risk or replenishment." });

    var date = asOf ?? await LatestAsOfDate(db, demoCompanyId);
    var answer = await assistant.AskAsync(demoCompanyId, date, days ?? 92, body.Question, targetCoverDays ?? 30);
    return Results.Ok(answer);
});

// ---------------------------------------------------------------------------------------------
// Uploads. The same ImportService the command line uses, so a file that passes here is the file
// that command would accept. "preview" validates and then rolls the transaction back, so nothing
// is written; "commit" runs the identical path and keeps it.
// ---------------------------------------------------------------------------------------------

static async Task<(string? Path, IResult? Error)> ReceiveCsv(HttpRequest request)
{
    if (!request.HasFormContentType)
        return (null, Results.BadRequest(new { error = "Send the file as multipart/form-data with a field named file." }));

    var form = await request.ReadFormAsync();
    var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
    if (file is null || file.Length == 0)
        return (null, Results.BadRequest(new { error = "No file was received." }));

    var path = Path.Combine(Path.GetTempPath(), $"wasel-upload-{Guid.NewGuid():N}{Path.GetExtension(file.FileName)}");
    await using var stream = File.Create(path);
    await file.CopyToAsync(stream);
    return (path, null);
}

app.MapPost("/api/imports/preview", async (HttpRequest request, WaselDbContext db, ImportService service, string? type) =>
{
    db.TenantCompanyId = demoCompanyId;
    var kind = (type ?? "stock").ToLowerInvariant();
    var (path, error) = await ReceiveCsv(request);
    if (error is not null) return error;

    var user = await db.AppUsers.FirstAsync(u => u.Email == "system@wasel.local");
    var transaction = await db.Database.BeginTransactionAsync();
    try
    {
        var report = kind == "sales"
            ? await service.ImportSalesAsync(path!, demoCompanyId, user.UserId, commit: false)
            : await service.ImportStockAsync(path!, demoCompanyId, user.UserId, commit: false);
        await transaction.RollbackAsync();
        return Results.Ok(new { preview = true, type = kind, written = false, report });
    }
    finally
    {
        await transaction.DisposeAsync();
        File.Delete(path!);
    }
});

app.MapPost("/api/imports", async (HttpRequest request, WaselDbContext db, ImportService service, string? type) =>
{
    db.TenantCompanyId = demoCompanyId;
    var kind = (type ?? "stock").ToLowerInvariant();
    var (path, error) = await ReceiveCsv(request);
    if (error is not null) return error;

    var user = await db.AppUsers.FirstAsync(u => u.Email == "system@wasel.local");
    try
    {
        var report = kind == "sales"
            ? await service.ImportSalesAsync(path!, demoCompanyId, user.UserId)
            : await service.ImportStockAsync(path!, demoCompanyId, user.UserId);
        return Results.Ok(new { preview = false, type = kind, written = report.Committed, report });
    }
    finally
    {
        File.Delete(path!);
    }
});

// ---------------------------------------------------------------------------------------------
// Review exports. A buyer reviews these two files outside the app and signs off on the order list,
// so the CSV carries the parameters it was produced with and nothing else: no identifiers the
// reader cannot check, no hidden state.
// ---------------------------------------------------------------------------------------------

static string Csv(string? value)
{
    var text = value ?? string.Empty;
    return text.Contains(',') || text.Contains('"') || text.Contains('\n')
        ? $"\"{text.Replace("\"", "\"\"")}\""
        : text;
}

app.MapGet("/api/stock-health/export", async (WaselDbContext db, StockHealthQuery query, DateTime? asOf, int? days) =>
{
    db.TenantCompanyId = demoCompanyId;
    var date = asOf ?? await LatestAsOfDate(db, demoCompanyId);
    var result = await query.RunAsync(demoCompanyId, date, days ?? 90);

    var csv = new StringBuilder();
    csv.AppendLine("# Wasel stock health review");
    csv.AppendLine($"# as_of,{result.AsOfDate:yyyy-MM-dd}");
    csv.AppendLine($"# sales_window,{result.WindowStart:yyyy-MM-dd} to {result.AsOfDate:yyyy-MM-dd} ({result.WindowDays} days)");
    csv.AppendLine("# generated_by,Wasel.Api /api/stock-health/export");
    csv.AppendLine("warehouse_code,warehouse,products,units_on_hand,stock_value_egp,below_min_stock,no_sales_in_window,days_of_cover");
    foreach (var w in result.Warehouses)
        csv.AppendLine(string.Join(',', new[]
        {
            Csv(w.WarehouseCode), Csv(w.WarehouseName),
            w.Products.ToString(CultureInfo.InvariantCulture),
            w.UnitsOnHand.ToString(CultureInfo.InvariantCulture),
            w.StockValue.ToString(CultureInfo.InvariantCulture),
            w.BelowMinStock.ToString(CultureInfo.InvariantCulture),
            w.NoSalesInWindow.ToString(CultureInfo.InvariantCulture),
            w.DaysOfCover.ToString(CultureInfo.InvariantCulture)
        }));
    csv.AppendLine(string.Join(',', new[]
    {
        "TOTAL", "", result.Warehouses.Sum(w => w.Products).ToString(CultureInfo.InvariantCulture),
        result.Warehouses.Sum(w => w.UnitsOnHand).ToString(CultureInfo.InvariantCulture),
        result.Warehouses.Sum(w => w.StockValue).ToString(CultureInfo.InvariantCulture),
        result.Warehouses.Sum(w => w.BelowMinStock).ToString(CultureInfo.InvariantCulture),
        result.Warehouses.Sum(w => w.NoSalesInWindow).ToString(CultureInfo.InvariantCulture), ""
    }));

    return Results.File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv",
        $"wasel-stock-health-{result.AsOfDate:yyyy-MM-dd}.csv");
});

app.MapGet("/api/replenishment/export", async (WaselDbContext db, ReplenishmentQuery query, DateTime? asOf, int? days,
    int? targetCoverDays, string? priority) =>
{
    db.TenantCompanyId = demoCompanyId;
    var date = asOf ?? await LatestAsOfDate(db, demoCompanyId);
    var result = await query.RunAsync(demoCompanyId, date, days ?? 92, targetCoverDays ?? 30, take: 100000);
    var items = string.IsNullOrWhiteSpace(priority)
        ? result.Items
        : result.Items.Where(r => string.Equals(r.Priority, priority, StringComparison.OrdinalIgnoreCase)).ToList();

    var csv = new StringBuilder();
    csv.AppendLine("# Wasel replenishment review - for a buyer to check and approve");
    csv.AppendLine($"# as_of,{result.AsOfDate:yyyy-MM-dd}");
    csv.AppendLine($"# sales_window,{result.WindowStart:yyyy-MM-dd} to {result.AsOfDate:yyyy-MM-dd} ({result.WindowDays} days)");
    csv.AppendLine($"# target_cover_days,{result.TargetCoverDays}");
    csv.AppendLine($"# priority_filter,{(string.IsNullOrWhiteSpace(priority) ? "all" : priority)}");
    csv.AppendLine($"# lines,{items.Count}  units,{items.Sum(i => i.RecommendedQty).ToString(CultureInfo.InvariantCulture)}  value_egp,{items.Sum(i => i.OrderValue).ToString(CultureInfo.InvariantCulture)}");
    csv.AppendLine($"# rule,{Csv(result.Rule)}");
    csv.AppendLine("warehouse_code,warehouse,sku,product,category,supplier,on_hand,on_order,avg_daily_sales,days_of_cover,lead_time_days,recommended_qty,unit_cost_egp,order_value_egp,priority");
    foreach (var i in items)
        csv.AppendLine(string.Join(',', new[]
        {
            Csv(i.WarehouseCode), Csv(i.WarehouseName), Csv(i.Sku), Csv(i.ProductName), Csv(i.Category),
            Csv(i.SupplierName), i.OnHand.ToString(CultureInfo.InvariantCulture),
            i.OnOrder.ToString(CultureInfo.InvariantCulture), i.AvgDailySales.ToString(CultureInfo.InvariantCulture),
            i.DaysOfCover.ToString(CultureInfo.InvariantCulture), i.LeadTimeDays.ToString(CultureInfo.InvariantCulture),
            i.RecommendedQty.ToString(CultureInfo.InvariantCulture), i.UnitCost.ToString(CultureInfo.InvariantCulture),
            i.OrderValue.ToString(CultureInfo.InvariantCulture), Csv(i.Priority)
        }));

    return Results.File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv",
        $"wasel-replenishment-{result.AsOfDate:yyyy-MM-dd}.csv");
});

app.Run();
return 0;

/// <summary>The question body for POST /api/assistant/ask.</summary>
// Every report is as-of a stock snapshot date, and the demo data is a fixed period, so a caller that
// does not name a date gets the newest snapshot in the database rather than today's empty one.
static async Task<DateTime> LatestAsOfDate(WaselDbContext db, int companyId)
{
    var latest = await db.StockSnapshots.AsNoTracking()
        .Where(s => s.CompanyId == companyId && s.RecordStatus == RecordStatus.Active)
        .MaxAsync(s => (DateTime?)s.AsOfDate);
    return latest ?? DateTime.UtcNow.Date;
}

public sealed record AssistantQuestion(string Question);
