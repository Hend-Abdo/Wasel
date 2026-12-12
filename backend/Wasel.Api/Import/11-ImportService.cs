using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wasel.Api.Data;
using Wasel.Api.Domain;

namespace Wasel.Api.Import;

public sealed record IssueSummary(string Code, string Severity, int Count);

public sealed record ImportReport(
    string ImportType,
    string FileName,
    long ImportBatchId,
    string FileSha256,
    int TotalRows,
    int ValidRows,
    int WarningRows,
    int ErrorRows,
    bool Committed,
    string BatchStatus,
    IReadOnlyList<IssueSummary> IssuesByCode,
    IReadOnlyList<string> SampleErrors);

/// <summary>
/// The import pipeline from docs/DATABASE_DESIGN.md sections 8 and 12: fingerprint, parse, validate,
/// then commit all or nothing. Every row is stored raw, every issue is stored with its stable code, and
/// every accepted record keeps a link to the row it came from.
/// </summary>
public sealed class ImportService
{
    private const int ChunkSize = 2000;

    private static readonly string[] StockTemplate =
    {
        "as_of_date", "warehouse_code", "sku", "product_name", "category", "unit",
        "quantity_on_hand", "quantity_on_order", "unit_cost", "min_stock_qty", "lead_time_days", "supplier_name"
    };

    private static readonly string[] SalesTemplate =
    {
        "sale_date", "warehouse_code", "sku", "quantity", "net_amount", "document_number", "line_number"
    };

    private static readonly string[] StockRequired = { "as_of_date", "warehouse_code", "sku", "quantity_on_hand" };
    private static readonly string[] SalesRequired = { "sale_date", "sku", "quantity" };

    private readonly WaselDbContext _db;

    public ImportService(WaselDbContext db) => _db = db;

    // ------------------------------------------------------------------ stock

    public async Task<ImportReport> ImportStockAsync(string path, int companyId, int uploadedByUserId,
        bool commit = true, CancellationToken ct = default)
    {
        var bytes = await File.ReadAllBytesAsync(path, ct);
        var sha = SHA256.HashData(bytes);
        var csv = CsvFile.Read(path);
        var now = DateTime.UtcNow;

        var existing = await FindDuplicateAsync(companyId, ImportType.Stock, sha, ct);
        if (existing is not null)
            return DuplicateReport("Stock", path, sha, csv.Rows.Count, existing);

        var batch = NewBatch(companyId, ImportType.Stock, path, bytes.Length, sha, uploadedByUserId, now);
        _db.ImportBatches.Add(batch);
        await _db.SaveChangesAsync(ct);

        var issues = new IssueLog(companyId, batch, now);

        if (await IsDuplicateFileAsync(companyId, ImportType.Stock, sha, batch.ImportBatchId, ct))
        {
            issues.Batch(IssueSeverity.Error, "FILE_ALREADY_IMPORTED",
                "An active batch with the same file fingerprint already exists for this company.");
            batch.Status = ImportBatchStatus.Failed;
            return await FinishAsync(issues, batch, csv.Rows.Count, 0, 0, 0, "Stock", ct);
        }

        if (MissingColumns(csv, StockRequired, issues))
        {
            batch.Status = ImportBatchStatus.Failed;
            return await FinishAsync(issues, batch, csv.Rows.Count, 0, 0, 0, "Stock", ct);
        }
        UnknownColumns(csv, StockTemplate, issues);

        var company = await _db.Companies.AsNoTracking().FirstAsync(c => c.CompanyId == companyId, ct);
        var today = Today(company.TimeZoneId);

        var warehouses = await _db.Warehouses.AsNoTracking()
            .Where(w => w.CompanyId == companyId)
            .ToDictionaryAsync(w => w.Code, w => w.WarehouseId, StringComparer.OrdinalIgnoreCase, ct);

        var products = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == companyId)
            .ToDictionaryAsync(p => p.Sku, p => p, StringComparer.OrdinalIgnoreCase, ct);

        var seen = new Dictionary<(int, string), int>();
        DateTime? batchDate = null;
        int valid = 0, warn = 0, error = 0;
        var accepted = new List<(long RowId, Dictionary<string, string?> Values)>();
        var chunkRows = new List<(ImportRow Row, int? Accepted)>();

        for (var i = 0; i < csv.Rows.Count; i++)
        {
            var raw = ToDictionary(csv, csv.Rows[i]);
            var row = new ImportRow
            {
                CompanyId = companyId,
                ImportBatchId = batch.ImportBatchId,
                RowNumber = i + 1,
                RawData = JsonSerializer.Serialize(raw),
                Status = ImportRowStatus.Pending
            };
            _db.ImportRows.Add(row);
            chunkRows.Add((row, null));

            var rowIssues = new List<(IssueSeverity, string, string?, string?, string)>();
            var values = new Dictionary<string, string?>();

            if (!TryDate(raw.GetValueOrDefault("as_of_date"), out var asOf))
                rowIssues.Add((IssueSeverity.Error, "INVALID_DATE", "as_of_date", raw.GetValueOrDefault("as_of_date"), "Date is not a valid ISO yyyy-MM-dd value."));
            else
            {
                if (batchDate is null) batchDate = asOf;
                else if (batchDate.Value != asOf!.Value)
                    rowIssues.Add((IssueSeverity.Error, "AS_OF_DATE_INCONSISTENT", "as_of_date", raw.GetValueOrDefault("as_of_date"),
                        $"This row says {asOf:yyyy-MM-dd} but the file started at {batchDate:yyyy-MM-dd}."));
                if (asOf!.Value > today)
                    rowIssues.Add((IssueSeverity.Error, "FUTURE_DATE", "as_of_date", raw.GetValueOrDefault("as_of_date"), "Stock cannot be reported for a future date."));
                values["as_of_date"] = asOf.Value.ToString("yyyy-MM-dd");
            }

            var warehouseCode = raw.GetValueOrDefault("warehouse_code")?.Trim();
            var warehouseId = 0;
            if (string.IsNullOrWhiteSpace(warehouseCode))
                rowIssues.Add((IssueSeverity.Error, "EMPTY_REQUIRED_VALUE", "warehouse_code", null, "warehouse_code is required."));
            else if (!warehouses.TryGetValue(warehouseCode!, out warehouseId))
                rowIssues.Add((IssueSeverity.Error, "WAREHOUSE_UNKNOWN", "warehouse_code", warehouseCode, "No warehouse with this code exists for the company."));
            values["warehouse_code"] = warehouseCode;

            var sku = raw.GetValueOrDefault("sku")?.Trim();
            if (string.IsNullOrWhiteSpace(sku))
                rowIssues.Add((IssueSeverity.Error, "EMPTY_REQUIRED_VALUE", "sku", null, "sku is required."));
            else if (!products.TryGetValue(sku!, out var product))
            {
                var name = raw.GetValueOrDefault("product_name");
                var unit = raw.GetValueOrDefault("unit");
                if (string.IsNullOrWhiteSpace(name))
                    rowIssues.Add((IssueSeverity.Error, "EMPTY_REQUIRED_VALUE", "product_name", null, "A new SKU needs a product_name."));
                if (string.IsNullOrWhiteSpace(unit))
                    rowIssues.Add((IssueSeverity.Error, "EMPTY_REQUIRED_VALUE", "unit", null, "A new SKU needs a unit."));
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(unit))
                    rowIssues.Add((IssueSeverity.Info, "NEW_PRODUCT", "sku", sku, "The product will be created when this batch is committed."));
            }
            else
            {
                var name = raw.GetValueOrDefault("product_name");
                var unit = raw.GetValueOrDefault("unit");
                if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, product.Name, StringComparison.Ordinal))
                    rowIssues.Add((IssueSeverity.Warning, "PRODUCT_ATTRIBUTE_MISMATCH", "product_name", name, $"Stored name is \"{product.Name}\". The stored value is kept."));
                if (!string.IsNullOrWhiteSpace(unit) && !string.Equals(unit, product.UnitOfMeasure, StringComparison.Ordinal))
                    rowIssues.Add((IssueSeverity.Warning, "PRODUCT_ATTRIBUTE_MISMATCH", "unit", unit, $"Stored unit is \"{product.UnitOfMeasure}\". The stored value is kept."));
            }
            values["sku"] = sku;

            var onHand = ParseDecimal(raw, "quantity_on_hand", rowIssues, required: true);
            if (onHand is < 0)
                rowIssues.Add((IssueSeverity.Warning, "NEGATIVE_STOCK", "quantity_on_hand", raw.GetValueOrDefault("quantity_on_hand"), "Negative stock is stored as reported."));
            var onOrder = ParseDecimal(raw, "quantity_on_order", rowIssues, required: false);
            if (onOrder is < 0)
                rowIssues.Add((IssueSeverity.Error, "NEGATIVE_ON_ORDER", "quantity_on_order", raw.GetValueOrDefault("quantity_on_order"), "Quantity on order cannot be negative."));
            var unitCost = ParseDecimal(raw, "unit_cost", rowIssues, required: false);
            var minStock = ParseDecimal(raw, "min_stock_qty", rowIssues, required: false);
            var leadTime = ParseInt(raw, "lead_time_days", rowIssues);

            values["product_name"] = raw.GetValueOrDefault("product_name");
            values["category"] = raw.GetValueOrDefault("category");
            values["unit"] = raw.GetValueOrDefault("unit");
            values["quantity_on_hand"] = onHand?.ToString(CultureInfo.InvariantCulture);
            values["quantity_on_order"] = onOrder?.ToString(CultureInfo.InvariantCulture);
            values["unit_cost"] = unitCost?.ToString(CultureInfo.InvariantCulture);
            values["min_stock_qty"] = minStock?.ToString(CultureInfo.InvariantCulture);
            values["lead_time_days"] = leadTime?.ToString(CultureInfo.InvariantCulture);
            values["supplier_name"] = raw.GetValueOrDefault("supplier_name");

            if (warehouseId != 0 && !string.IsNullOrWhiteSpace(sku))
            {
                var key = (warehouseId, sku!);
                if (seen.TryGetValue(key, out var firstRow))
                    rowIssues.Add((IssueSeverity.Error, "DUPLICATE_KEY_IN_FILE", "sku", sku, $"The same product and warehouse already appear on row {firstRow}."));
                else seen[key] = i + 1;
            }

            row.ParsedData = JsonSerializer.Serialize(values);
            row.RowHash = HashOf(values);
            row.Status = StatusOf(rowIssues);

            foreach (var (severity, code, field, original, message) in rowIssues)
                issues.Row(row, severity, code, field, original, message);

            switch (row.Status)
            {
                case ImportRowStatus.Error: error++; break;
                case ImportRowStatus.Warning: warn++; break;
                default: valid++; break;
            }

            if (row.Status != ImportRowStatus.Error)
            {
                accepted.Add((0, values));
                chunkRows[^1] = (row, accepted.Count - 1);
            }

            if (chunkRows.Count >= ChunkSize)
            {
                await _db.SaveChangesAsync(ct);
                foreach (var (chunkRow, acceptedIndex) in chunkRows)
                {
                    if (acceptedIndex is not int index) continue;
                    accepted[index] = (chunkRow.ImportRowId, accepted[index].Values);
                }
                chunkRows.Clear();
                _db.ChangeTracker.Clear();
                _db.ImportBatches.Attach(batch);
            }
        }

        await _db.SaveChangesAsync(ct);
        foreach (var (chunkRow, acceptedIndex) in chunkRows)
        {
            if (acceptedIndex is not int index) continue;
            accepted[index] = (chunkRow.ImportRowId, accepted[index].Values);
        }
        chunkRows.Clear();
        _db.ChangeTracker.Clear();
        _db.ImportBatches.Attach(batch);

        batch.TotalRows = csv.Rows.Count;
        batch.ValidRows = valid;
        batch.WarningRows = warn;
        batch.ErrorRows = error;
        batch.PeriodStart = batchDate;
        batch.PeriodEnd = batchDate;
        batch.Status = ImportBatchStatus.Validated;

        if (commit && error == 0 && batchDate is not null)
        {
            var date = batchDate.Value;
            var clashing = await _db.StockSnapshots.AsNoTracking()
                .Where(s => s.CompanyId == companyId && s.RecordStatus == RecordStatus.Active && s.AsOfDate == date
                            && warehouses.Values.Contains(s.WarehouseId))
                .Select(s => s.WarehouseId).Distinct().ToListAsync(ct);
            if (clashing.Count > 0)
            {
                var codes = warehouses.Where(kv => clashing.Contains(kv.Value)).Select(kv => kv.Key);
                issues.Batch(IssueSeverity.Error, "SNAPSHOT_ALREADY_EXISTS",
                    $"An active stock snapshot for {date:yyyy-MM-dd} already exists for: {string.Join(", ", codes)}.");
            }
            else
            {
                await CommitStockAsync(batch, companyId, accepted, products, warehouses, uploadedByUserId, ct);
            }
        }

        return await FinishAsync(issues, batch, csv.Rows.Count, valid, warn, error, "Stock", ct);
    }

    private Task CommitStockAsync(ImportBatch batch, int companyId,
        List<(long RowId, Dictionary<string, string?> Values)> rows,
        Dictionary<string, Product> knownProducts, Dictionary<string, int> warehouses,
        int userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var created = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rowId, values) in rows)
        {
            var sku = values["sku"]!;
            Product? product = null;
            if (knownProducts.TryGetValue(sku, out var existing)) product = existing;
            else if (!created.TryGetValue(sku, out product))
            {
                product = new Product
                {
                    CompanyId = companyId,
                    Sku = sku,
                    Name = string.IsNullOrWhiteSpace(values["product_name"]) ? sku : values["product_name"]!,
                    Category = string.IsNullOrWhiteSpace(values["category"]) ? null : values["category"],
                    UnitOfMeasure = string.IsNullOrWhiteSpace(values["unit"]) ? "piece" : values["unit"]!,
                    LeadTimeDays = values["lead_time_days"] is { Length: > 0 } lt ? short.Parse(lt, CultureInfo.InvariantCulture) : null,
                    PreferredSupplierName = string.IsNullOrWhiteSpace(values["supplier_name"]) ? null : values["supplier_name"],
                    IsActive = true,
                    CreatedByImportBatchId = batch.ImportBatchId,
                    CreatedAt = now
                };
                _db.Products.Add(product);
                created[sku] = product;
            }

            var snapshot = new StockSnapshot
            {
                CompanyId = companyId,
                WarehouseId = warehouses[values["warehouse_code"]!],
                AsOfDate = DateTime.Parse(values["as_of_date"]!, CultureInfo.InvariantCulture),
                QuantityOnHand = decimal.Parse(values["quantity_on_hand"]!, CultureInfo.InvariantCulture),
                QuantityOnOrder = values["quantity_on_order"] is { Length: > 0 } oo ? decimal.Parse(oo, CultureInfo.InvariantCulture) : null,
                UnitCost = values["unit_cost"] is { Length: > 0 } uc ? decimal.Parse(uc, CultureInfo.InvariantCulture) : null,
                MinStockQty = values["min_stock_qty"] is { Length: > 0 } ms ? decimal.Parse(ms, CultureInfo.InvariantCulture) : null,
                ImportBatchId = batch.ImportBatchId,
                ImportRowId = rowId,
                RecordStatus = RecordStatus.Active,
                CreatedAt = now
            };
            if (product.ProductId != 0) snapshot.ProductId = product.ProductId;
            else snapshot.Product = product;

            _db.StockSnapshots.Add(snapshot);
        }

        MarkCommitted(batch, companyId, userId, now);
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ sales

    public async Task<ImportReport> ImportSalesAsync(string path, int companyId, int uploadedByUserId,
        bool commit = true, CancellationToken ct = default)
    {
        var bytes = await File.ReadAllBytesAsync(path, ct);
        var sha = SHA256.HashData(bytes);
        var csv = CsvFile.Read(path);
        var now = DateTime.UtcNow;

        var existing = await FindDuplicateAsync(companyId, ImportType.Sales, sha, ct);
        if (existing is not null)
            return DuplicateReport("Sales", path, sha, csv.Rows.Count, existing);

        var batch = NewBatch(companyId, ImportType.Sales, path, bytes.Length, sha, uploadedByUserId, now);
        _db.ImportBatches.Add(batch);
        await _db.SaveChangesAsync(ct);

        var issues = new IssueLog(companyId, batch, now);

        if (await IsDuplicateFileAsync(companyId, ImportType.Sales, sha, batch.ImportBatchId, ct))
        {
            issues.Batch(IssueSeverity.Error, "FILE_ALREADY_IMPORTED",
                "An active batch with the same file fingerprint already exists for this company.");
            batch.Status = ImportBatchStatus.Failed;
            return await FinishAsync(issues, batch, csv.Rows.Count, 0, 0, 0, "Sales", ct);
        }

        if (MissingColumns(csv, SalesRequired, issues))
        {
            batch.Status = ImportBatchStatus.Failed;
            return await FinishAsync(issues, batch, csv.Rows.Count, 0, 0, 0, "Sales", ct);
        }
        UnknownColumns(csv, SalesTemplate, issues);

        var company = await _db.Companies.AsNoTracking().FirstAsync(c => c.CompanyId == companyId, ct);
        var today = Today(company.TimeZoneId);

        var warehouses = await _db.Warehouses.AsNoTracking()
            .Where(w => w.CompanyId == companyId)
            .ToDictionaryAsync(w => w.Code, w => w.WarehouseId, StringComparer.OrdinalIgnoreCase, ct);

        var products = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == companyId)
            .ToDictionaryAsync(p => p.Sku, p => p.ProductId, StringComparer.OrdinalIgnoreCase, ct);

        var singleWarehouse = warehouses.Count == 1 ? warehouses.Values.First() : 0;
        var seenLines = new HashSet<(int, string, int)>();
        var seenHashes = new Dictionary<string, int>();
        DateTime? minDate = null, maxDate = null;
        int valid = 0, warn = 0, error = 0;
        var accepted = new List<(long RowId, Dictionary<string, string?> Values)>();
        var chunkRows = new List<(ImportRow Row, int? Accepted)>();

        for (var i = 0; i < csv.Rows.Count; i++)
        {
            var raw = ToDictionary(csv, csv.Rows[i]);
            var row = new ImportRow
            {
                CompanyId = companyId,
                ImportBatchId = batch.ImportBatchId,
                RowNumber = i + 1,
                RawData = JsonSerializer.Serialize(raw),
                Status = ImportRowStatus.Pending
            };
            _db.ImportRows.Add(row);
            chunkRows.Add((row, null));

            var rowIssues = new List<(IssueSeverity, string, string?, string?, string)>();
            var values = new Dictionary<string, string?>();

            if (!TryDate(raw.GetValueOrDefault("sale_date"), out var saleDate))
                rowIssues.Add((IssueSeverity.Error, "INVALID_DATE", "sale_date", raw.GetValueOrDefault("sale_date"), "Date is not a valid ISO yyyy-MM-dd value."));
            else
            {
                if (saleDate!.Value > today)
                    rowIssues.Add((IssueSeverity.Error, "FUTURE_DATE", "sale_date", raw.GetValueOrDefault("sale_date"), "A sale cannot happen in the future."));
                minDate = minDate is null || saleDate < minDate ? saleDate : minDate;
                maxDate = maxDate is null || saleDate > maxDate ? saleDate : maxDate;
                values["sale_date"] = saleDate.Value.ToString("yyyy-MM-dd");
            }

            var warehouseCode = raw.GetValueOrDefault("warehouse_code")?.Trim();
            var warehouseId = singleWarehouse;
            if (!string.IsNullOrWhiteSpace(warehouseCode))
            {
                if (!warehouses.TryGetValue(warehouseCode!, out warehouseId))
                    rowIssues.Add((IssueSeverity.Error, "WAREHOUSE_UNKNOWN", "warehouse_code", warehouseCode, "No warehouse with this code exists for the company."));
            }
            else if (singleWarehouse == 0)
                rowIssues.Add((IssueSeverity.Error, "EMPTY_REQUIRED_VALUE", "warehouse_code", null, "warehouse_code is required when the company has more than one warehouse."));
            values["warehouse_code"] = warehouseCode;

            var sku = raw.GetValueOrDefault("sku")?.Trim();
            if (string.IsNullOrWhiteSpace(sku))
                rowIssues.Add((IssueSeverity.Error, "EMPTY_REQUIRED_VALUE", "sku", null, "sku is required."));
            else if (!products.ContainsKey(sku!))
                rowIssues.Add((IssueSeverity.Error, "SKU_UNKNOWN", "sku", sku, "Sales files never create products. Import the stock file for this SKU first."));
            values["sku"] = sku;

            var quantity = ParseDecimal(raw, "quantity", rowIssues, required: true);
            if (quantity is 0)
                rowIssues.Add((IssueSeverity.Error, "ZERO_QUANTITY", "quantity", raw.GetValueOrDefault("quantity"), "A sales line of zero units is not stored."));
            values["quantity"] = quantity?.ToString(CultureInfo.InvariantCulture);

            var net = ParseDecimal(raw, "net_amount", rowIssues, required: false);
            values["net_amount"] = net?.ToString(CultureInfo.InvariantCulture);

            var doc = raw.GetValueOrDefault("document_number")?.Trim();
            var line = ParseInt(raw, "line_number", rowIssues);
            if (!string.IsNullOrWhiteSpace(doc) && line is null)
                rowIssues.Add((IssueSeverity.Error, "EMPTY_REQUIRED_VALUE", "line_number", null, "line_number is required when document_number is present."));
            values["document_number"] = doc;
            values["line_number"] = line?.ToString(CultureInfo.InvariantCulture);

            if (warehouseId != 0 && !string.IsNullOrWhiteSpace(doc) && line is not null)
            {
                if (!seenLines.Add((warehouseId, doc!, line.Value)))
                    rowIssues.Add((IssueSeverity.Error, "DUPLICATE_KEY_IN_FILE", "line_number", line.Value.ToString(CultureInfo.InvariantCulture), "The same document line appears twice in this file."));
            }

            var hash = HashOf(values);
            if (string.IsNullOrWhiteSpace(doc))
            {
                var key = Convert.ToHexString(hash);
                if (seenHashes.TryGetValue(key, out var firstRow))
                    rowIssues.Add((IssueSeverity.Warning, "POSSIBLE_DUPLICATE_ROW", null, null, $"Identical to row {firstRow} and there is no document number to tell them apart."));
                else seenHashes[key] = i + 1;
            }

            row.ParsedData = JsonSerializer.Serialize(values);
            row.RowHash = hash;
            row.Status = StatusOf(rowIssues);

            foreach (var (severity, code, field, original, message) in rowIssues)
                issues.Row(row, severity, code, field, original, message);

            switch (row.Status)
            {
                case ImportRowStatus.Error: error++; break;
                case ImportRowStatus.Warning: warn++; break;
                default: valid++; break;
            }

            if (row.Status != ImportRowStatus.Error)
            {
                accepted.Add((0, values));
                chunkRows[^1] = (row, accepted.Count - 1);
            }

            if (chunkRows.Count >= ChunkSize)
            {
                await _db.SaveChangesAsync(ct);
                foreach (var (chunkRow, acceptedIndex) in chunkRows)
                {
                    if (acceptedIndex is not int index) continue;
                    accepted[index] = (chunkRow.ImportRowId, accepted[index].Values);
                }
                chunkRows.Clear();
                _db.ChangeTracker.Clear();
                _db.ImportBatches.Attach(batch);
            }
        }

        await _db.SaveChangesAsync(ct);
        foreach (var (chunkRow, acceptedIndex) in chunkRows)
        {
            if (acceptedIndex is not int index) continue;
            accepted[index] = (chunkRow.ImportRowId, accepted[index].Values);
        }
        chunkRows.Clear();
        _db.ChangeTracker.Clear();
        _db.ImportBatches.Attach(batch);

        batch.TotalRows = csv.Rows.Count;
        batch.ValidRows = valid;
        batch.WarningRows = warn;
        batch.ErrorRows = error;
        batch.PeriodStart = minDate;
        batch.PeriodEnd = maxDate;
        batch.Status = ImportBatchStatus.Validated;

        if (commit && error == 0)
        {
            var overlap = await HasPeriodOverlapAsync(companyId, warehouses.Values.ToList(), minDate, maxDate, ct);
            if (overlap is not null)
                issues.Batch(IssueSeverity.Error, "PERIOD_OVERLAP",
                    $"Active sales already exist for {overlap} inside {minDate:yyyy-MM-dd} to {maxDate:yyyy-MM-dd}.");
            else
                await CommitSalesAsync(batch, companyId, accepted, products, warehouses, uploadedByUserId, ct);
        }

        return await FinishAsync(issues, batch, csv.Rows.Count, valid, warn, error, "Sales", ct);
    }

    private Task CommitSalesAsync(ImportBatch batch, int companyId,
        List<(long RowId, Dictionary<string, string?> Values)> rows,
        Dictionary<string, int> products, Dictionary<string, int> warehouses, int userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        foreach (var (rowId, values) in rows)
        {
            _db.SalesRecords.Add(new SalesRecord
            {
                CompanyId = companyId,
                WarehouseId = warehouses[values["warehouse_code"]!],
                ProductId = products[values["sku"]!],
                SaleDate = DateTime.Parse(values["sale_date"]!, CultureInfo.InvariantCulture),
                Quantity = decimal.Parse(values["quantity"]!, CultureInfo.InvariantCulture),
                NetAmount = values["net_amount"] is { Length: > 0 } n ? decimal.Parse(n, CultureInfo.InvariantCulture) : null,
                DocumentNumber = values["document_number"],
                LineNumber = values["line_number"] is { Length: > 0 } l ? int.Parse(l, CultureInfo.InvariantCulture) : null,
                ImportBatchId = batch.ImportBatchId,
                ImportRowId = rowId,
                RecordStatus = RecordStatus.Active,
                CreatedAt = now
            });
        }

        MarkCommitted(batch, companyId, userId, now);
        return Task.CompletedTask;
    }

    private void MarkCommitted(ImportBatch batch, int companyId, int userId, DateTime now)
    {
        batch.Status = ImportBatchStatus.Committed;
        batch.CommittedAt = now;
        batch.CommittedByUserId = userId;

        _db.AuditLogs.Add(new AuditLog
        {
            CompanyId = companyId,
            ActorType = ActorType.System,
            ActorUserId = userId,
            EventType = "Import.Committed",
            EntityType = nameof(ImportBatch),
            EntityId = batch.ImportBatchId,
            OccurredAt = now,
            DetailsJson = JsonSerializer.Serialize(new
            {
                batch.FileName, batch.ImportType, batch.TotalRows, batch.ValidRows, batch.WarningRows
            })
        });
    }

    // ------------------------------------------------------------------ helpers

    private static ImportBatch NewBatch(int companyId, ImportType type, string path, long size, byte[] sha, int userId, DateTime now)
        => new()
        {
            CompanyId = companyId,
            ImportType = type,
            SourceFormat = SourceFormat.CSV,
            FileName = Path.GetFileName(path),
            FileSizeBytes = size,
            FileSha256 = sha,
            Status = ImportBatchStatus.Uploaded,
            UploadedByUserId = userId,
            UploadedAt = now
        };

    private async Task<ImportReport> FinishAsync(IssueLog issues, ImportBatch batch, int total,
        int valid, int warn, int error, string type, CancellationToken ct)
    {
        foreach (var issue in issues.Materialize()) _db.ImportRowIssues.Add(issue);
        await _db.SaveChangesAsync(ct);
        return issues.ToReport(batch, total, valid, warn, error, type);
    }

    /// <summary>
    /// The same file, byte for byte, already belongs to this company. The database also enforces this
    /// with a unique index on (company, import type, fingerprint); checking first means a second upload
    /// is answered with a clear message instead of a constraint violation.
    /// </summary>
    private async Task<ImportBatch?> FindDuplicateAsync(int companyId, ImportType type, byte[] sha, CancellationToken ct)
        => await _db.ImportBatches.AsNoTracking().FirstOrDefaultAsync(b =>
            b.CompanyId == companyId && b.ImportType == type && b.FileSha256 == sha
            && (b.Status == ImportBatchStatus.Uploaded || b.Status == ImportBatchStatus.Validated
                || b.Status == ImportBatchStatus.Committed || b.Status == ImportBatchStatus.Failed), ct);

    private static ImportReport DuplicateReport(string type, string path, byte[] sha, int totalRows, ImportBatch existing)
        => new(type, Path.GetFileName(path), existing.ImportBatchId, Convert.ToHexString(sha),
            totalRows, 0, 0, totalRows, false, nameof(ImportBatchStatus.Failed),
            new[] { new IssueSummary("FILE_ALREADY_IMPORTED", nameof(IssueSeverity.Error), 1) },
            new[]
            {
                $"FILE_ALREADY_IMPORTED: this file is already import batch #{existing.ImportBatchId} " +
                $"({existing.Status}, uploaded {existing.UploadedAt:yyyy-MM-dd HH:mm} UTC). Nothing was written again."
            });

    private async Task<bool> IsDuplicateFileAsync(int companyId, ImportType type, byte[] sha, long currentBatchId, CancellationToken ct)
        => await _db.ImportBatches.AsNoTracking().AnyAsync(b =>
            b.CompanyId == companyId && b.ImportType == type && b.ImportBatchId != currentBatchId
            && b.FileSha256 == sha
            && (b.Status == ImportBatchStatus.Uploaded || b.Status == ImportBatchStatus.Validated || b.Status == ImportBatchStatus.Committed), ct);

    private async Task<string?> HasPeriodOverlapAsync(int companyId, List<int> warehouseIds, DateTime? from, DateTime? to, CancellationToken ct)
    {
        if (from is null || to is null || warehouseIds.Count == 0) return null;
        var start = from.Value.Date;
        var end = to.Value.Date;
        var overlap = await _db.SalesRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.RecordStatus == RecordStatus.Active
                        && warehouseIds.Contains(r.WarehouseId)
                        && r.SaleDate >= start && r.SaleDate <= end)
            .Select(r => r.WarehouseId).Distinct().ToListAsync(ct);
        if (overlap.Count == 0) return null;
        var codes = await _db.Warehouses.AsNoTracking().Where(w => overlap.Contains(w.WarehouseId)).Select(w => w.Code).ToListAsync(ct);
        return string.Join(", ", codes);
    }

    private static bool MissingColumns(CsvFile csv, string[] required, IssueLog issues)
    {
        var missing = required.Where(r => !csv.Headers.Any(h => string.Equals(h, r, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var m in missing)
            issues.Batch(IssueSeverity.Error, "MISSING_REQUIRED_COLUMN", $"The required column \"{m}\" is missing.");
        return missing.Count > 0;
    }

    private static void UnknownColumns(CsvFile csv, string[] template, IssueLog issues)
    {
        foreach (var header in csv.Headers.Where(h => !template.Any(t => string.Equals(t, h, StringComparison.OrdinalIgnoreCase))))
            issues.Batch(IssueSeverity.Info, "UNKNOWN_COLUMN", $"Column \"{header}\" is not part of the template and is ignored.");
    }

    private static Dictionary<string, string?> ToDictionary(CsvFile csv, IReadOnlyList<string> row)
    {
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < csv.Headers.Count; i++)
            map[csv.Headers[i]] = i < row.Count ? row[i] : null;
        return map;
    }

    private static ImportRowStatus StatusOf(List<(IssueSeverity, string, string?, string?, string)> issues)
        => issues.Any(i => i.Item1 == IssueSeverity.Error) ? ImportRowStatus.Error
         : issues.Any(i => i.Item1 == IssueSeverity.Warning) ? ImportRowStatus.Warning
         : ImportRowStatus.Valid;

    private static byte[] HashOf(Dictionary<string, string?> values)
    {
        var canonical = string.Join("|", values.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));
        return SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical));
    }

    private static bool TryDate(string? text, out DateTime? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return false;
        value = parsed.Date;
        return true;
    }

    private static decimal? ParseDecimal(Dictionary<string, string?> raw, string column,
        List<(IssueSeverity, string, string?, string?, string)> issues, bool required)
    {
        var text = raw.GetValueOrDefault(column);
        if (string.IsNullOrWhiteSpace(text))
        {
            if (required)
                issues.Add((IssueSeverity.Error, "EMPTY_REQUIRED_VALUE", column, null, $"{column} is required. A blank is not zero."));
            return null;
        }
        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            issues.Add((IssueSeverity.Error, "INVALID_NUMBER", column, text, $"{column} is not a number."));
            return null;
        }
        return value;
    }

    private static int? ParseInt(Dictionary<string, string?> raw, string column,
        List<(IssueSeverity, string, string?, string?, string)> issues)
    {
        var text = raw.GetValueOrDefault(column);
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            issues.Add((IssueSeverity.Error, "INVALID_NUMBER", column, text, $"{column} is not a whole number."));
            return null;
        }
        return value;
    }

    private static DateTime Today(string timeZoneId)
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz).Date;
        }
        catch (TimeZoneNotFoundException) { return DateTime.UtcNow.Date; }
        catch (InvalidTimeZoneException) { return DateTime.UtcNow.Date; }
    }

    /// <summary>Collects issues while rows are parsed, then writes them once the rows have ids.</summary>
    private sealed class IssueLog
    {
        private readonly int _companyId;
        private readonly ImportBatch _batch;
        private readonly DateTime _now;
        private readonly List<(ImportRow? Row, IssueSeverity Severity, string Code, string? Field, string? Original, string Message)> _items = new();

        public IssueLog(int companyId, ImportBatch batch, DateTime now)
        {
            _companyId = companyId; _batch = batch; _now = now;
        }

        public void Batch(IssueSeverity severity, string code, string message)
            => _items.Add((null, severity, code, null, null, message));

        public void Row(ImportRow row, IssueSeverity severity, string code, string? field, string? original, string message)
            => _items.Add((row, severity, code, field, original, message));

        public IEnumerable<ImportRowIssue> Materialize() => _items.Select(i => new ImportRowIssue
        {
            CompanyId = _companyId,
            ImportBatchId = _batch.ImportBatchId,
            ImportRowId = i.Row?.ImportRowId,
            Severity = i.Severity,
            Code = i.Code,
            FieldName = i.Field,
            OriginalValue = i.Original is { Length: > 200 } ? i.Original[..200] : i.Original,
            Message = i.Message,
            CreatedAt = _now
        });

        public ImportReport ToReport(ImportBatch batch, int total, int valid, int warn, int error, string type)
        {
            var byCode = _items
                .GroupBy(i => (i.Code, i.Severity))
                .Select(g => new IssueSummary(g.Key.Code, g.Key.Severity.ToString(), g.Count()))
                .OrderByDescending(i => i.Count)
                .ToList();

            var samples = _items.Where(i => i.Severity == IssueSeverity.Error)
                .Take(5)
                .Select(i => $"{i.Code}: {i.Message}")
                .ToList();

            return new ImportReport(type, batch.FileName, batch.ImportBatchId, Convert.ToHexString(batch.FileSha256),
                total, valid, warn, error, batch.Status == ImportBatchStatus.Committed, batch.Status.ToString(), byCode, samples);
        }
    }
}
