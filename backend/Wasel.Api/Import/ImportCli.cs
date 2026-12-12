using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Wasel.Api.Data;
using Wasel.Api.Domain;
using Wasel.Api.Queries;

namespace Wasel.Api.Import;

/// <summary>
/// Command line entry point: "dotnet run -- import --warehouses ... --stock ... --sales ...".
/// It creates the demo company and its warehouses (administrators do that, not imports: BR-11),
/// imports the two files in order, then prints stock health so a person can read the result.
/// </summary>
public static class ImportCli
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        var options = Parse(args.Skip(1).ToArray());
        if (!options.TryGetValue("stock", out var stockPath) && !options.TryGetValue("sales", out _))
        {
            Console.Error.WriteLine("Usage: dotnet run -- import --company \"Company name\" --warehouses warehouses.csv --stock stock.csv --sales sales.csv [--asof 2026-09-30] [--days 90]");
            return 2;
        }

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaselDbContext>();
        var importService = new ImportService(db);
        var stockHealth = new StockHealthQuery(db);

        // PostgreSQL is migrated with the checked-in migration. SQL Server has no migration in this
        // repository (its schema is docs/sql/InitialCreate.sql), so it is created straight from the model.
        if (db.Database.IsNpgsql())
            await db.Database.MigrateAsync();
        else
            await db.Database.EnsureCreatedAsync();

        var companyName = options.GetValueOrDefault("company") ?? "Wasel Demo Distribution";
        var company = await db.Companies.FirstOrDefaultAsync(c => c.Name == companyName);
        if (company is null)
        {
            company = new Company
            {
                Name = companyName,
                CurrencyCode = "EGP",
                TimeZoneId = "Africa/Cairo",
                DefaultLeadTimeDays = 7,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.Companies.Add(company);
            await db.SaveChangesAsync();
            Console.WriteLine($"Created company #{company.CompanyId} \"{company.Name}\"");
        }
        db.TenantCompanyId = company.CompanyId;

        var systemUser = await db.AppUsers.FirstOrDefaultAsync(u => u.Email == "system@wasel.local");
        if (systemUser is null)
        {
            systemUser = new AppUser
            {
                Email = "system@wasel.local",
                DisplayName = "Import system",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.AppUsers.Add(systemUser);
            await db.SaveChangesAsync();
            db.CompanyUsers.Add(new CompanyUser
            {
                CompanyId = company.CompanyId,
                UserId = systemUser.UserId,
                Role = CompanyRole.Owner,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        if (options.TryGetValue("warehouses", out var warehousePath))
        {
            var created = await EnsureWarehousesAsync(db, company.CompanyId, warehousePath);
            Console.WriteLine($"Warehouses: {created} created from {Path.GetFileName(warehousePath)}");
        }

        if (stockPath is not null)
        {
            var report = await importService.ImportStockAsync(stockPath, company.CompanyId, systemUser.UserId);
            PrintReport(report);
        }

        if (options.TryGetValue("sales", out var salesPath))
        {
            var report = await importService.ImportSalesAsync(salesPath, company.CompanyId, systemUser.UserId);
            PrintReport(report);
        }

        // Freshly written tables have no statistics, which made the first stock health query slow.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlRawAsync("ANALYZE");

        if (options.TryGetValue("asof", out var asOfText))
        {
            var asOf = DateTime.Parse(asOfText, CultureInfo.InvariantCulture);
            var days = int.Parse(options.GetValueOrDefault("days") ?? "90", CultureInfo.InvariantCulture);
            var result = await stockHealth.RunAsync(company.CompanyId, asOf, days);
            PrintStockHealth(result);
        }

        return 0;
    }

    private static async Task<int> EnsureWarehousesAsync(WaselDbContext db, int companyId, string path)
    {
        var csv = CsvFile.Read(path);
        var existing = await db.Warehouses.Where(w => w.CompanyId == companyId).Select(w => w.Code).ToListAsync();
        var created = 0;

        foreach (var row in csv.Rows)
        {
            var code = Value(csv, row, "warehouse_code") ?? Value(csv, row, "code");
            var name = Value(csv, row, "name") ?? Value(csv, row, "Branch_Name") ?? code;
            if (string.IsNullOrWhiteSpace(code) || existing.Contains(code!, StringComparer.OrdinalIgnoreCase)) continue;

            db.Warehouses.Add(new Warehouse
            {
                CompanyId = companyId,
                Code = code!,
                Name = name!,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            created++;
        }

        await db.SaveChangesAsync();
        return created;
    }

    private static string? Value(CsvFile csv, IReadOnlyList<string> row, string column)
    {
        var index = csv.Headers.ToList().FindIndex(h => string.Equals(h, column, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index < row.Count ? row[index] : null;
    }

    private static void PrintReport(ImportReport report)
    {
        Console.WriteLine();
        Console.WriteLine($"--- {report.ImportType} import: {report.FileName}");
        Console.WriteLine($"    batch #{report.ImportBatchId}  sha256 {report.FileSha256[..16]}...");
        Console.WriteLine($"    rows {report.TotalRows}  valid {report.ValidRows}  warnings {report.WarningRows}  errors {report.ErrorRows}");
        Console.WriteLine($"    status {report.BatchStatus}  committed {report.Committed}");
        foreach (var issue in report.IssuesByCode)
            Console.WriteLine($"    {issue.Severity,-7} {issue.Code,-28} {issue.Count,7}");
        foreach (var sample in report.SampleErrors)
            Console.WriteLine($"    example: {sample}");
    }

    private static void PrintStockHealth(StockHealthResult result)
    {
        Console.WriteLine();
        Console.WriteLine($"Stock health for {result.AsOfDate:yyyy-MM-dd}, sales window {result.WindowStart:yyyy-MM-dd} to {result.AsOfDate:yyyy-MM-dd} ({result.WindowDays} days)");
        Console.WriteLine();
        Console.WriteLine($"{"WH",-6} {"Warehouse",-26} {"SKUs",5} {"Units",10} {"Value EGP",14} {"Below min",10} {"No sales",9} {"Cover d",8}");
        Console.WriteLine(new string('-', 95));
        foreach (var row in result.Warehouses)
        {
            Console.WriteLine($"{row.WarehouseCode,-6} {Truncate(row.WarehouseName, 26),-26} {row.Products,5} {row.UnitsOnHand,10:N0} {row.StockValue,14:N0} {row.BelowMinStock,10} {row.NoSalesInWindow,9} {row.DaysOfCover,8:N1}");
        }
        Console.WriteLine(new string('-', 95));
        Console.WriteLine($"{result.Warehouses.Sum(w => w.Products),6} {"",-26} {"",5} {result.Warehouses.Sum(w => w.UnitsOnHand),10:N0} {result.Warehouses.Sum(w => w.StockValue),14:N0} {result.Warehouses.Sum(w => w.BelowMinStock),10} {result.Warehouses.Sum(w => w.NoSalesInWindow),9}");
    }

    private static string Truncate(string value, int length)
        => value.Length <= length ? value : value[..(length - 1)] + "~";

    private static Dictionary<string, string> Parse(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) continue;
            var key = args[i][2..];
            var value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "true";
            result[key] = value;
        }
        return result;
    }
}
