using Microsoft.EntityFrameworkCore;
using Wasel.Api.Data;
using Wasel.Api.Import;
using Wasel.Api.Queries;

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
        note = "Reads the Wasel database. Endpoints: /api/imports, /api/stock-health, /api/stockout-risk, /api/replenishment."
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
    var date = asOf ?? DateTime.UtcNow.Date;
    var result = await query.RunAsync(demoCompanyId, date, days ?? 90);
    return Results.Ok(result);
});

app.MapGet("/api/stockout-risk", async (WaselDbContext db, StockoutRiskQuery query, DateTime? asOf, int? days, int? take) =>
{
    db.TenantCompanyId = demoCompanyId;
    var date = asOf ?? DateTime.UtcNow.Date;
    var result = await query.RunAsync(demoCompanyId, date, days ?? 92, take ?? 50);
    return Results.Ok(result);
});

app.MapGet("/api/replenishment", async (WaselDbContext db, ReplenishmentQuery query, DateTime? asOf, int? days,
    int? targetCoverDays, int? take) =>
{
    db.TenantCompanyId = demoCompanyId;
    var date = asOf ?? DateTime.UtcNow.Date;
    var result = await query.RunAsync(demoCompanyId, date, days ?? 92, targetCoverDays ?? 30, take ?? 50);
    return Results.Ok(result);
});

app.Run();
return 0;
