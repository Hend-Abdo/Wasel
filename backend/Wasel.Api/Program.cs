using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Wasel.Api.Assistant;
using Wasel.Api.Auth;
using Wasel.Api.Data;
using Wasel.Api.Domain;
using Wasel.Api.Endpoints;
using Wasel.Api.Import;
using Wasel.Api.Queries;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpContextAccessor();
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173", "http://localhost:4173", "http://127.0.0.1:4173")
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
builder.Services.AddScoped<ProductCatalogQuery>();
builder.Services.AddScoped<AssistantService>();

// ---------------------------------------------------------------- authentication and roles
// The signing key is never compiled in. WASEL_JWT_KEY (or Auth:JwtKey) holds it; with neither set the
// API generates a random key for the life of the process and logs that tokens will not survive a restart.
var jwt = new JwtOptions
{
    Key = Environment.GetEnvironmentVariable("WASEL_JWT_KEY") ?? builder.Configuration["Auth:JwtKey"] ?? string.Empty,
    Issuer = builder.Configuration["Auth:Issuer"] ?? "wasel-api",
    Audience = builder.Configuration["Auth:Audience"] ?? "wasel-app",
    ExpiryMinutes = builder.Configuration.GetValue("Auth:ExpiryMinutes", 480)
};
if (string.IsNullOrWhiteSpace(jwt.Key))
{
    jwt.Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    jwt.GeneratedKey = true;
}
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<TokenService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = jwt.SigningKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = System.Security.Claims.ClaimTypes.Name,
            RoleClaimType = WaselClaims.Role
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("WaselUser", p => p.RequireAuthenticatedUser());
    // Reading inventory, reports and the assistant: every signed-in role.
    options.AddPolicy("ReadInventory", p => p.RequireAuthenticatedUser()
        .RequireClaim(WaselClaims.Role, "Owner", "OperationsManager", "WarehouseManager", "SalesSupervisor"));
    // Writing data: the owner, operations and warehouse management. A sales supervisor reads only.
    options.AddPolicy("ManageImports", p => p.RequireAuthenticatedUser()
        .RequireClaim(WaselClaims.Role, "Owner", "OperationsManager", "WarehouseManager"));
    // Product and warehouse master data: the people who own what is on the shelf and what is on order.
    options.AddPolicy("ManageCatalog", p => p.RequireAuthenticatedUser()
        .RequireClaim(WaselClaims.Role, "Owner", "OperationsManager", "WarehouseManager"));
    options.AddPolicy("OwnerOnly", p => p.RequireAuthenticatedUser()
        .RequireClaim(WaselClaims.Role, "Owner"));
});

// The model is optional. With no key, AssistantService uses its deterministic router.
var assistantOptions = builder.Configuration.GetSection("Assistant").Get<LanguageModelOptions>()
    ?? new LanguageModelOptions();
assistantOptions.Provider ??= Environment.GetEnvironmentVariable("WASEL_LLM_PROVIDER");
assistantOptions.ApiKey ??= Environment.GetEnvironmentVariable("WASEL_LLM_API_KEY");
assistantOptions.BaseUrl ??= Environment.GetEnvironmentVariable("WASEL_LLM_BASE_URL");
assistantOptions.Model ??= Environment.GetEnvironmentVariable("WASEL_LLM_MODEL");
assistantOptions.ThinkingLevel ??= Environment.GetEnvironmentVariable("WASEL_LLM_THINKING");

// Flash is the right default here: the backend does all the arithmetic in SQL and the model only
// picks which tool to call and explains the figures it is handed, so a larger model buys nothing
// and costs more. Override with WASEL_LLM_MODEL when a different model is genuinely wanted.
if (string.IsNullOrWhiteSpace(assistantOptions.Model))
    assistantOptions.Model = "gemini-2.5-flash";
builder.Services.AddSingleton(assistantOptions);
builder.Services.AddHttpClient<LanguageModelClient>((sp, client) =>
{
    client.Timeout = TimeSpan.FromSeconds(60);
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

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapCatalogEndpoints();
app.MapAuditEndpoints();
app.MapDocumentEndpoints();

if (jwt.GeneratedKey)
    app.Logger.LogWarning("WASEL_JWT_KEY is not set: a random signing key was generated for this process, so tokens stop working when it restarts. Set WASEL_JWT_KEY for anything but a quick local run.");

app.MapGet("/api/health", async (WaselDbContext db) =>
{
    var canConnect = await db.Database.CanConnectAsync();
    return Results.Ok(new
    {
        status = "ok",
        application = "Wasel API",
        version = "0.4.0",
        provider = db.Database.ProviderName,
        databaseReachable = canConnect,
        authentication = "JWT bearer (HS256)",
        note = "Reads the Wasel database. Every data endpoint requires a token and is scoped to the company in that token."
    });
});

// ---------------------------------------------------------------------------------------------
// Data endpoints. The tenant is the company in the caller's token: never a body field, never a query
// parameter. The query filters on the context are a second line of defence behind that.
// ---------------------------------------------------------------------------------------------

static TenantContext? Tenant(HttpContext http) => TenantContext.FromClaims(http.User);

static async Task<DateTime> LatestAsOfDate(WaselDbContext db, int companyId)
{
    var latest = await db.StockSnapshots.AsNoTracking()
        .Where(s => s.CompanyId == companyId && s.RecordStatus == RecordStatus.Active)
        .MaxAsync(s => (DateTime?)s.AsOfDate);
    return latest ?? DateTime.UtcNow.Date;
}

app.MapGet("/api/imports", async (HttpContext http, WaselDbContext db) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var batches = await db.ImportBatches
        .OrderByDescending(b => b.UploadedAt)
        .Select(b => new
        {
            b.ImportBatchId,
            ImportType = b.ImportType.ToString(),
            b.FileName,
            b.FileSizeBytes,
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
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/imports/{importBatchId:long}", async (long importBatchId, HttpContext http, WaselDbContext db) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var batch = await db.ImportBatches.AsNoTracking()
        .FirstOrDefaultAsync(b => b.ImportBatchId == importBatchId);
    if (batch is null) return Results.NotFound(new { error = "No import batch with that id in this company." });

    var issues = await db.ImportRowIssues.AsNoTracking()
        .Where(i => i.ImportBatchId == importBatchId)
        .GroupBy(i => new { i.Code, i.Severity, i.Message })
        .Select(g => new { g.Key.Code, Severity = g.Key.Severity.ToString(), g.Key.Message, Count = g.Count() })
        .OrderByDescending(x => x.Count)
        .Take(40)
        .ToListAsync();
    var sampleRows = await db.ImportRowIssues.AsNoTracking()
        .Where(i => i.ImportBatchId == importBatchId)
        .OrderBy(i => i.ImportRowIssueId)
        .Take(20)
        .Select(i => new { i.Code, Severity = i.Severity.ToString(), i.FieldName, i.OriginalValue, i.Message })
        .ToListAsync();

    return Results.Ok(new
    {
        batch.ImportBatchId,
        ImportType = batch.ImportType.ToString(),
        batch.FileName,
        batch.FileSizeBytes,
        FileSha256 = Convert.ToHexString(batch.FileSha256),
        Status = batch.Status.ToString(),
        batch.TotalRows,
        batch.ValidRows,
        batch.WarningRows,
        batch.ErrorRows,
        batch.PeriodStart,
        batch.PeriodEnd,
        batch.UploadedAt,
        batch.CommittedAt,
        issues,
        sampleRows
    });
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/stock-health", async (HttpContext http, WaselDbContext db, StockHealthQuery query, DateTime? asOf, int? days) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 90);
    return Results.Ok(result);
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/stockout-risk", async (HttpContext http, WaselDbContext db, StockoutRiskQuery query, DateTime? asOf, int? days, int? take) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 92, take ?? 50);
    return Results.Ok(result);
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/replenishment", async (HttpContext http, WaselDbContext db, ReplenishmentQuery query, DateTime? asOf, int? days,
    int? targetCoverDays, int? take) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 92, targetCoverDays ?? 30, take ?? 50);
    return Results.Ok(result);
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/slow-moving", async (HttpContext http, WaselDbContext db, SlowMovingQuery query, DateTime? asOf, int? days,
    int? slowCoverDays, int? take) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 92, slowCoverDays ?? 180, take ?? 50);
    return Results.Ok(result);
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/excess-stock", async (HttpContext http, WaselDbContext db, ExcessStockQuery query, DateTime? asOf, int? days,
    int? targetCoverDays, int? take) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 92, targetCoverDays ?? 90, take ?? 50);
    return Results.Ok(result);
}).RequireAuthorization("ReadInventory");

// ---------------------------------------------------------------------------------------------
// Inventory: the product list and one product's stock by warehouse. Both read the same snapshot and
// sales window as the reports, so a figure on the Inventory page and the same figure in a report agree.
// ---------------------------------------------------------------------------------------------

app.MapGet("/api/products", async (HttpContext http, WaselDbContext db, ProductCatalogQuery catalog, DateTime? asOf,
    int? days, string? search, string? category, int? warehouseId, string? status, string? sort, int? page, int? pageSize) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await catalog.RunAsync(tenant.CompanyId, date, days ?? 92, search, category, warehouseId,
        status, sort ?? "value", page ?? 1, pageSize ?? 25);
    return Results.Ok(result);
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/products/{productId:int}", async (int productId, HttpContext http, WaselDbContext db,
    ProductCatalogQuery catalog, DateTime? asOf, int? days) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await catalog.DetailAsync(tenant.CompanyId, productId, date, days ?? 92);
    return result is null ? Results.NotFound(new { error = "No product with that id in this company." }) : Results.Ok(result);
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/warehouses", async (HttpContext http, WaselDbContext db, DateTime? asOf, int? days) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var from = date.AddDays(-((days ?? 92) - 1));
    var stock = await db.StockSnapshots.AsNoTracking()
        .Where(s => s.CompanyId == tenant.CompanyId && s.RecordStatus == RecordStatus.Active && s.AsOfDate == date)
        .GroupBy(s => s.WarehouseId)
        .Select(g => new
        {
            WarehouseId = g.Key,
            Products = g.Count(),
            Units = g.Sum(x => x.QuantityOnHand),
            Value = g.Sum(x => x.QuantityOnHand * (x.UnitCost ?? 0m)),
            BelowMin = g.Count(x => x.MinStockQty != null && x.QuantityOnHand < x.MinStockQty)
        })
        .ToListAsync();
    var warehouses = await db.Warehouses.AsNoTracking()
        .Where(w => w.CompanyId == tenant.CompanyId)
        .OrderBy(w => w.Code)
        .ToListAsync();
    var sold = await db.SalesRecords.AsNoTracking()
        .Where(r => r.CompanyId == tenant.CompanyId && r.RecordStatus == RecordStatus.Active
                    && r.SaleDate >= from && r.SaleDate <= date)
        .GroupBy(r => r.WarehouseId)
        .Select(g => new { WarehouseId = g.Key, Quantity = g.Sum(x => x.Quantity) })
        .ToListAsync();

    return Results.Ok(new
    {
        asOfDate = date,
        windowDays = days ?? 92,
        warehouses = warehouses.Select(w =>
        {
            var s = stock.FirstOrDefault(x => x.WarehouseId == w.WarehouseId);
            var units = s?.Units ?? 0m;
            var qty = sold.FirstOrDefault(x => x.WarehouseId == w.WarehouseId)?.Quantity ?? 0m;
            var avg = (days ?? 92) > 0 ? qty / (days ?? 92) : 0m;
            return new
            {
                w.WarehouseId,
                w.Code,
                w.Name,
                w.IsActive,
                products = s?.Products ?? 0,
                unitsOnHand = units,
                stockValue = s?.Value ?? 0m,
                belowMinStock = s?.BelowMin ?? 0,
                unitsSoldInWindow = qty,
                daysOfCover = avg > 0 ? Math.Round(units / avg, 1) : (decimal?)null
            };
        })
    });
}).RequireAuthorization("ReadInventory");

// ---------------------------------------------------------------------------------------------
// The assistant. It answers only from the tools below, which run the same queries the dashboard
// uses; no figure in an answer is written by a model. With WASEL_LLM_* set, the model chooses the
// tool and writes the explanation; without it, the deterministic router does both.
// ---------------------------------------------------------------------------------------------

app.MapGet("/api/assistant/status", (AssistantService assistant) => Results.Ok(new
{
    model = assistant.ModelDescription,
    provider = assistant.Provider,
    configured = assistant.ModelConfigured,
    mode = assistant.ModelConfigured ? "language model with tool calling" : "deterministic router (no model key)",
    hint = "Set WASEL_LLM_API_KEY / WASEL_LLM_MODEL / WASEL_LLM_BASE_URL (and WASEL_LLM_PROVIDER=gemini for Google)."
}));

app.MapGet("/api/assistant/tools", (AssistantService assistant) => Results.Ok(new
{
    model = assistant.ModelDescription,
    configured = assistant.ModelConfigured,
    note = "Each tool runs a query against the database. The model chooses among these tools and explains their results; it never computes a figure.",
    tools = assistant.Tools.Select(t => new { t.Name, t.Description, parameters = t.Parameters.Select(p => new { p.Name, p.Type, p.Description }) })
})).RequireAuthorization("ReadInventory");

app.MapPost("/api/assistant/ask", async (AssistantQuestion body, HttpContext http, WaselDbContext db,
    AssistantService assistant, DateTime? asOf, int? days, int? targetCoverDays) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    if (string.IsNullOrWhiteSpace(body.Question))
        return Results.BadRequest(new { error = "Ask a question about stock health, stockout risk, replenishment, slow-moving or excess stock." });
    if (body.Question.Length > 1000)
        return Results.BadRequest(new { error = "Keep the question under 1000 characters." });

    var history = (body.History ?? Array.Empty<AssistantTurn>())
        .Where(h => !string.IsNullOrWhiteSpace(h.Content) && (h.Role == "user" || h.Role == "assistant"))
        .Select(h => new AssistantTurn(h.Role, h.Content.Length > 1500 ? h.Content[..1500] : h.Content))
        .TakeLast(12)
        .ToList();

    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var answer = await assistant.AskAsync(tenant.CompanyId, date, days ?? 92, body.Question, targetCoverDays ?? 30, history);
    return Results.Ok(answer);
}).RequireAuthorization("ReadInventory");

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

static bool IsDuplicate(ImportReport report)
    => report.IssuesByCode.Any(i => i.Code == "FILE_ALREADY_IMPORTED");

app.MapPost("/api/imports/preview", async (HttpRequest request, HttpContext http, WaselDbContext db, ImportService service, string? type) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var kind = (type ?? "stock").ToLowerInvariant();
    var (path, error) = await ReceiveCsv(request);
    if (error is not null) return error;

    var transaction = await db.Database.BeginTransactionAsync();
    try
    {
        var report = kind == "sales"
            ? await service.ImportSalesAsync(path!, tenant.CompanyId, tenant.UserId, commit: false)
            : await service.ImportStockAsync(path!, tenant.CompanyId, tenant.UserId, commit: false);
        await transaction.RollbackAsync();
        if (IsDuplicate(report))
            return Results.Conflict(new { preview = true, type = kind, written = false, duplicate = true, report });
        return Results.Ok(new { preview = true, type = kind, written = false, report });
    }
    finally
    {
        await transaction.DisposeAsync();
        File.Delete(path!);
    }
}).RequireAuthorization("ManageImports");

app.MapPost("/api/imports", async (HttpRequest request, HttpContext http, WaselDbContext db, ImportService service, string? type) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var kind = (type ?? "stock").ToLowerInvariant();
    var (path, error) = await ReceiveCsv(request);
    if (error is not null) return error;

    try
    {
        var report = kind == "sales"
            ? await service.ImportSalesAsync(path!, tenant.CompanyId, tenant.UserId)
            : await service.ImportStockAsync(path!, tenant.CompanyId, tenant.UserId);
        if (IsDuplicate(report))
            return Results.Conflict(new { preview = false, type = kind, written = false, duplicate = true, report });
        return Results.Ok(new { preview = false, type = kind, written = report.Committed, report });
    }
    finally
    {
        File.Delete(path!);
    }
}).RequireAuthorization("ManageImports");

// ---------------------------------------------------------------------------------------------
// Review exports. A buyer reviews these files outside the app and signs off on the order list,
// so each CSV carries the parameters it was produced with and nothing else: no identifiers the
// reader cannot check, no hidden state.
// ---------------------------------------------------------------------------------------------

static string Csv(string? value)
{
    var text = value ?? string.Empty;
    return text.Contains(',') || text.Contains('"') || text.Contains('\n')
        ? $"\"{text.Replace("\"", "\"\"")}\""
        : text;
}

app.MapGet("/api/stock-health/export", async (HttpContext http, WaselDbContext db, StockHealthQuery query, DateTime? asOf, int? days) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 90);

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
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/replenishment/export", async (HttpContext http, WaselDbContext db, ReplenishmentQuery query, DateTime? asOf, int? days,
    int? targetCoverDays, string? priority) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 92, targetCoverDays ?? 30, take: 100000);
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
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/stockout-risk/export", async (HttpContext http, WaselDbContext db, StockoutRiskQuery query, DateTime? asOf, int? days) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 92, take: 100000);

    var csv = new StringBuilder();
    csv.AppendLine("# Wasel stockout risk review");
    csv.AppendLine($"# as_of,{result.AsOfDate:yyyy-MM-dd}");
    csv.AppendLine($"# sales_window,{result.WindowStart:yyyy-MM-dd} to {result.AsOfDate:yyyy-MM-dd} ({result.WindowDays} days)");
    csv.AppendLine($"# rule,{Csv(result.Rule)}");
    csv.AppendLine($"# pairs,{result.PairsWithStock}  with_sales,{result.PairsWithSales}  stock_value_in_critical_egp,{result.StockValueInCriticalItems.ToString(CultureInfo.InvariantCulture)}");
    csv.AppendLine("warehouse_code,warehouse,sku,product,category,on_hand,on_order,units_sold_in_window,avg_daily_sales,days_of_cover,lead_time_days,risk,stock_value_egp");
    foreach (var i in result.Items)
        csv.AppendLine(string.Join(',', new[]
        {
            Csv(i.WarehouseCode), Csv(i.WarehouseName), Csv(i.Sku), Csv(i.ProductName), Csv(i.Category),
            i.OnHand.ToString(CultureInfo.InvariantCulture), i.OnOrder.ToString(CultureInfo.InvariantCulture),
            i.UnitsSoldInWindow.ToString(CultureInfo.InvariantCulture), i.AvgDailySales.ToString(CultureInfo.InvariantCulture),
            i.DaysOfCover.ToString(CultureInfo.InvariantCulture), i.LeadTimeDays.ToString(CultureInfo.InvariantCulture),
            Csv(i.Risk), i.StockValue.ToString(CultureInfo.InvariantCulture)
        }));

    return Results.File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv",
        $"wasel-stockout-risk-{result.AsOfDate:yyyy-MM-dd}.csv");
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/slow-moving/export", async (HttpContext http, WaselDbContext db, SlowMovingQuery query, DateTime? asOf, int? days,
    int? slowCoverDays) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 92, slowCoverDays ?? 180, take: 100000);

    var csv = new StringBuilder();
    csv.AppendLine("# Wasel slow-moving stock review");
    csv.AppendLine($"# as_of,{result.AsOfDate:yyyy-MM-dd}");
    csv.AppendLine($"# sales_window,{result.WindowStart:yyyy-MM-dd} to {result.AsOfDate:yyyy-MM-dd} ({result.WindowDays} days)");
    csv.AppendLine($"# rule,{Csv(result.Rule)}");
    csv.AppendLine($"# pairs_with_stock,{result.PairsWithStock}  value_in_no_sale_and_slow_egp,{result.ValueInSlowItems.ToString(CultureInfo.InvariantCulture)}");
    csv.AppendLine("warehouse_code,warehouse,sku,product,category,on_hand,units_sold_in_window,avg_daily_sales,days_of_cover,last_sale_date,days_since_last_sale,status,stock_value_egp");
    foreach (var i in result.Items)
        csv.AppendLine(string.Join(',', new[]
        {
            Csv(i.WarehouseCode), Csv(i.WarehouseName), Csv(i.Sku), Csv(i.ProductName), Csv(i.Category),
            i.OnHand.ToString(CultureInfo.InvariantCulture), i.UnitsSoldInWindow.ToString(CultureInfo.InvariantCulture),
            i.AvgDailySales.ToString(CultureInfo.InvariantCulture),
            i.DaysOfCover?.ToString(CultureInfo.InvariantCulture) ?? "",
            i.LastSaleDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            i.DaysSinceLastSale?.ToString(CultureInfo.InvariantCulture) ?? "",
            Csv(i.Status), i.StockValue.ToString(CultureInfo.InvariantCulture)
        }));

    return Results.File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv",
        $"wasel-slow-moving-{result.AsOfDate:yyyy-MM-dd}.csv");
}).RequireAuthorization("ReadInventory");

app.MapGet("/api/excess-stock/export", async (HttpContext http, WaselDbContext db, ExcessStockQuery query, DateTime? asOf, int? days,
    int? targetCoverDays) =>
{
    var tenant = Tenant(http);
    if (tenant is null) return Results.Unauthorized();
    db.TenantCompanyId = tenant.CompanyId;
    var date = asOf ?? await LatestAsOfDate(db, tenant.CompanyId);
    var result = await query.RunAsync(tenant.CompanyId, date, days ?? 92, targetCoverDays ?? 90, take: 100000);

    var csv = new StringBuilder();
    csv.AppendLine("# Wasel excess stock review");
    csv.AppendLine($"# as_of,{result.AsOfDate:yyyy-MM-dd}");
    csv.AppendLine($"# sales_window,{result.WindowStart:yyyy-MM-dd} to {result.AsOfDate:yyyy-MM-dd} ({result.WindowDays} days)");
    csv.AppendLine($"# target_cover_days,{result.TargetCoverDays}");
    csv.AppendLine($"# rule,{Csv(result.Rule)}");
    csv.AppendLine($"# pairs_over_target,{result.PairsOverTarget}  excess_units,{result.TotalExcessUnits.ToString(CultureInfo.InvariantCulture)}  excess_value_egp,{result.TotalExcessValue.ToString(CultureInfo.InvariantCulture)}");
    csv.AppendLine("warehouse_code,warehouse,sku,product,category,on_hand,avg_daily_sales,days_of_cover,excess_units,excess_value_egp,status");
    foreach (var i in result.Items)
        csv.AppendLine(string.Join(',', new[]
        {
            Csv(i.WarehouseCode), Csv(i.WarehouseName), Csv(i.Sku), Csv(i.ProductName), Csv(i.Category),
            i.OnHand.ToString(CultureInfo.InvariantCulture), i.AvgDailySales.ToString(CultureInfo.InvariantCulture),
            i.DaysOfCover.ToString(CultureInfo.InvariantCulture), i.ExcessUnits.ToString(CultureInfo.InvariantCulture),
            i.ExcessValue.ToString(CultureInfo.InvariantCulture), Csv(i.Status)
        }));

    return Results.File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv",
        $"wasel-excess-stock-{result.AsOfDate:yyyy-MM-dd}.csv");
}).RequireAuthorization("ReadInventory");

await DemoSeed.RunAsync(app);
app.Run();
return 0;

/// <summary>The question body for POST /api/assistant/ask, with optional earlier turns for follow-ups.</summary>
public sealed record AssistantQuestion(string Question, IReadOnlyList<AssistantTurn>? History = null);
