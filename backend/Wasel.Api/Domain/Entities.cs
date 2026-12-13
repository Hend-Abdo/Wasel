namespace Wasel.Api.Domain;

// Enumerations are stored as strings with CHECK constraints so the data stays readable
// in SQL Server, and so a new value is a migration rather than a magic number.
public enum ImportType { Stock, Sales }
public enum SourceFormat { CSV, XLSX }
public enum ImportBatchStatus { Uploaded, Validated, Committed, Discarded, Failed, Superseded, Reverted }
public enum ImportRowStatus { Pending, Valid, Warning, Error }
public enum IssueSeverity { Error, Warning, Info }
public enum RecordStatus { Active, Superseded, Reverted }
public enum CompanyRole { Owner, OperationsManager, WarehouseManager, SalesSupervisor }
public enum ActorType { User, System, AI }
public enum FindingType { StockoutRisk, Overstock, SlowMover, InsufficientData }
public enum ConfidenceLevel { High, Medium, Low }
public enum DecisionStatus { Pending, Accepted, Modified, Rejected }
public enum RecommendationStatus { Draft, Approved, Rejected, Superseded }
public enum ExplanationSource { Template, AI }

/// <summary>The tenant. Holds the currency, the time zone and the fallback lead time.</summary>
public class Company
{
    public int CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string CurrencyCode { get; set; } = "EGP";
    public string TimeZoneId { get; set; } = "Africa/Cairo";
    public short? DefaultLeadTimeDays { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>Global user table. The tenant comes from <see cref="CompanyUser"/>, never from the user row.</summary>
public class AppUser
{
    public int UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? PasswordHash { get; set; }
    public bool IsActive { get; set; } = true;
    public short FailedLoginCount { get; set; }
    public DateTime? LockoutEndAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>A person's role inside one company.</summary>
public class CompanyUser
{
    public int CompanyId { get; set; }
    public int UserId { get; set; }
    public CompanyRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }

    public Company? Company { get; set; }
    public AppUser? User { get; set; }
}

public class Warehouse
{
    public int WarehouseId { get; set; }
    public int CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public Company? Company { get; set; }
}

public class Product
{
    public int ProductId { get; set; }
    public int CompanyId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public string? Category { get; set; }
    public string UnitOfMeasure { get; set; } = string.Empty;
    public short? LeadTimeDays { get; set; }
    public string? PreferredSupplierName { get; set; }
    public bool IsActive { get; set; } = true;
    public long? CreatedByImportBatchId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public Company? Company { get; set; }
    public ImportBatch? CreatedByImportBatch { get; set; }
}

/// <summary>One uploaded file: who, when, its fingerprint and its lifecycle status.</summary>
/// <summary>
/// A document a company uploaded for the assistant to read: a supplier price list, a contract, a
/// delivery note. The text is stored with the document so answers can quote it back with the file
/// name and page, and it is never used as a source of inventory figures.
/// </summary>
public class SupplierDocument
{
    public long SupplierDocumentId { get; set; }
    public int CompanyId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public int PageCount { get; set; }
    public int CharacterCount { get; set; }
    public int ChunkCount { get; set; }
    /// <summary>
    /// Which embedding model produced this document's vectors, e.g. gemini-embedding-001 (3072
    /// dimensions). Null when the document was stored without a model key. Retrieval only compares
    /// vectors from the same model, so a model change degrades to keyword search instead of scoring
    /// incompatible vectors against each other.
    /// </summary>
    public string? EmbeddingModel { get; set; }
    public bool IsSample { get; set; }
    public int UploadedByUserId { get; set; }
    public DateTime UploadedAt { get; set; }
    public Company? Company { get; set; }
}

/// <summary>
/// One passage of a document, with its embedding. The embedding is stored as an array rather than a
/// pgvector column so the schema applies on any PostgreSQL 16 without an extension; similarity is
/// computed in the API over a company's chunks, which is small by design.
/// </summary>
public class DocumentChunk
{
    public long DocumentChunkId { get; set; }
    public int CompanyId { get; set; }
    public long SupplierDocumentId { get; set; }
    public int ChunkIndex { get; set; }
    public int PageNumber { get; set; }
    public string Content { get; set; } = string.Empty;
    public double[] Embedding { get; set; } = Array.Empty<double>();
    public SupplierDocument? Document { get; set; }
}

public class ImportBatch
{
    public long ImportBatchId { get; set; }
    public int CompanyId { get; set; }
    public ImportType ImportType { get; set; }
    public SourceFormat SourceFormat { get; set; }
    public string FileName { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public byte[] FileSha256 { get; set; } = Array.Empty<byte>();
    public ImportBatchStatus Status { get; set; }
    public DateTime? PeriodStart { get; set; }
    public DateTime? PeriodEnd { get; set; }
    public int TotalRows { get; set; }
    public int ValidRows { get; set; }
    public int WarningRows { get; set; }
    public int ErrorRows { get; set; }
    public int UploadedByUserId { get; set; }
    public DateTime UploadedAt { get; set; }
    public int? CommittedByUserId { get; set; }
    public DateTime? CommittedAt { get; set; }
    public int? RevertedByUserId { get; set; }
    public DateTime? RevertedAt { get; set; }
    public string? RevertReason { get; set; }
    public long? ReplacesImportBatchId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public Company? Company { get; set; }
    public AppUser? UploadedBy { get; set; }
}

/// <summary>The raw row exactly as uploaded, plus the normalized values the commit will use.</summary>
public class ImportRow
{
    public long ImportRowId { get; set; }
    public int CompanyId { get; set; }
    public long ImportBatchId { get; set; }
    public int RowNumber { get; set; }
    public string RawData { get; set; } = "{}";
    public string? ParsedData { get; set; }
    public byte[]? RowHash { get; set; }
    public ImportRowStatus Status { get; set; }

    public ImportBatch? ImportBatch { get; set; }
}

public class ImportRowIssue
{
    public long ImportRowIssueId { get; set; }
    public int CompanyId { get; set; }
    public long ImportBatchId { get; set; }
    public long? ImportRowId { get; set; }
    public IssueSeverity Severity { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? FieldName { get; set; }
    public string? OriginalValue { get; set; }
    public string Message { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public ImportBatch? ImportBatch { get; set; }
}

/// <summary>Stock on hand for one product in one warehouse on one date, as reported. Append only.</summary>
public class StockSnapshot
{
    public long StockSnapshotId { get; set; }
    public int CompanyId { get; set; }
    public int WarehouseId { get; set; }
    public int ProductId { get; set; }
    public DateTime AsOfDate { get; set; }
    public decimal QuantityOnHand { get; set; }
    public decimal? QuantityOnOrder { get; set; }
    public decimal? UnitCost { get; set; }
    public decimal? MinStockQty { get; set; }
    public long ImportBatchId { get; set; }
    public long ImportRowId { get; set; }
    public RecordStatus RecordStatus { get; set; } = RecordStatus.Active;
    public DateTime CreatedAt { get; set; }

    public Warehouse? Warehouse { get; set; }
    public Product? Product { get; set; }
}

/// <summary>One sales line as reported. Append only; negative quantity means a return.</summary>
public class SalesRecord
{
    public long SalesRecordId { get; set; }
    public int CompanyId { get; set; }
    public int WarehouseId { get; set; }
    public int ProductId { get; set; }
    public DateTime SaleDate { get; set; }
    public decimal Quantity { get; set; }
    public decimal? NetAmount { get; set; }
    public string? DocumentNumber { get; set; }
    public int? LineNumber { get; set; }
    public long ImportBatchId { get; set; }
    public long ImportRowId { get; set; }
    public RecordStatus RecordStatus { get; set; } = RecordStatus.Active;
    public DateTime CreatedAt { get; set; }

    public Warehouse? Warehouse { get; set; }
    public Product? Product { get; set; }
}

/// <summary>A replenishment review: one calculation run and its sign-off.</summary>
public class Recommendation
{
    public long RecommendationId { get; set; }
    public int CompanyId { get; set; }
    public RecommendationStatus Status { get; set; }
    public DateTime StockAsOfDate { get; set; }
    public DateTime SalesWindowStart { get; set; }
    public DateTime SalesWindowEnd { get; set; }
    public string CalculationVersion { get; set; } = string.Empty;
    public string ParametersJson { get; set; } = "{}";
    public int ProductsAnalyzed { get; set; }
    public int ItemsFlagged { get; set; }
    public int? GeneratedByUserId { get; set; }
    public DateTime GeneratedAt { get; set; }
    public int? DecidedByUserId { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public long? SupersededByRecommendationId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public Company? Company { get; set; }
}

/// <summary>Which import batches fed one review, so the inputs can be rebuilt later.</summary>
public class RecommendationInputBatch
{
    public int CompanyId { get; set; }
    public long RecommendationId { get; set; }
    public long ImportBatchId { get; set; }

    public Recommendation? Recommendation { get; set; }
    public ImportBatch? ImportBatch { get; set; }
}

/// <summary>One finding per product and warehouse, with its inputs, outputs and the human decision.</summary>
public class RecommendationItem
{
    public long RecommendationItemId { get; set; }
    public int CompanyId { get; set; }
    public long RecommendationId { get; set; }
    public int WarehouseId { get; set; }
    public int ProductId { get; set; }
    public FindingType FindingType { get; set; }
    public long StockSnapshotId { get; set; }
    public decimal QuantityOnHand { get; set; }
    public decimal? QuantityOnOrder { get; set; }
    public decimal SalesQtyInWindow { get; set; }
    public int SalesRecordCount { get; set; }
    public decimal? AvgDailySales { get; set; }
    public short? LeadTimeDays { get; set; }
    public string? LeadTimeSource { get; set; }
    public decimal? DaysOfCover { get; set; }
    public decimal? ReorderPointQty { get; set; }
    public decimal? SuggestedOrderQty { get; set; }
    public ConfidenceLevel? ConfidenceLevel { get; set; }
    public string? LimitationsText { get; set; }
    public string CalculationTraceJson { get; set; } = "{}";
    public string? ExplanationText { get; set; }
    public ExplanationSource? ExplanationSource { get; set; }
    public string? ExplanationModel { get; set; }
    public DateTime? ExplanationGeneratedAt { get; set; }
    public DecisionStatus DecisionStatus { get; set; } = DecisionStatus.Pending;
    public decimal? ApprovedQuantity { get; set; }
    public int? DecidedByUserId { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public Recommendation? Recommendation { get; set; }
    public Warehouse? Warehouse { get; set; }
    public Product? Product { get; set; }
}

/// <summary>Append-only record of imports, recommendations and approvals.</summary>
public class AuditLog
{
    public long AuditLogId { get; set; }
    public int? CompanyId { get; set; }
    public ActorType ActorType { get; set; }
    public int? ActorUserId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public long? EntityId { get; set; }
    public DateTime OccurredAt { get; set; }
    public Guid? CorrelationId { get; set; }
    public string? DetailsJson { get; set; }
    public string? IpAddress { get; set; }
}

/// <summary>
/// A one-time password reset code issued by an owner. Only the hash of the code is stored, it expires,
/// it is single-use, and a wrong guess counts against it, so a leaked database cannot be turned into a
/// password reset. No email is sent: the owner passes the code on themselves.
/// </summary>
public class PasswordReset
{
    public long PasswordResetId { get; set; }
    public int UserId { get; set; }
    public string CodeHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public int IssuedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public short FailedAttempts { get; set; }

    public AppUser? User { get; set; }
}
