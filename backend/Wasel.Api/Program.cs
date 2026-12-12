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

// SQL Server is the target. The connection string comes from configuration or the environment,
// so a laptop and a hosted instance only differ by one value.
var connectionString = builder.Configuration.GetConnectionString("Wasel")
    ?? Environment.GetEnvironmentVariable("WASEL_CONNECTION")
    ?? "Server=(localdb)\\MSSQLLocalDB;Database=Wasel;Trusted_Connection=True;TrustServerCertificate=True";

builder.Services.AddDbContext<WaselDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddScoped<ImportService>();
builder.Services.AddScoped<StockHealthQuery>();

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

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    application = "Wasel API",
    version = "0.2.0",
    note = "Starter API. The database schema and the CSV import pipeline exist; business modules are next."
}));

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

app.MapGet("/api/stock-health", async (StockHealthQuery query, DateTime? asOf, int? days) =>
{
    var date = asOf ?? DateTime.UtcNow.Date;
    var result = await query.RunAsync(demoCompanyId, date, days ?? 90);
    return Results.Ok(result);
});

app.Run();
return 0;
