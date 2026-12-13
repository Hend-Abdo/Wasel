using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wasel.Api.Domain;

namespace Wasel.Api.Data;

/// <summary>
/// The Wasel schema: fourteen tables, one shared database, CompanyId on every tenant table.
/// SQL Server keeps the full T-SQL shape: ISJSON checks, filtered indexes, rowversion. PostgreSQL gets the
/// same model in PostgreSQL terms: json validity checks, partial indexes, a plain concurrency token. The
/// model still loads on SQLite, which exists only for throwaway experiments; see docs/SQL_LOAD.md.
/// </summary>
public class WaselDbContext : DbContext
{
    /// <summary>Tenant for the global query filters. Zero means "no tenant set" and matches nothing.</summary>
    public int TenantCompanyId { get; set; }

    public WaselDbContext(DbContextOptions<WaselDbContext> options) : base(options) { }

    public DbSet<Company> Companies => Set<Company>();
    public DbSet<AppUser> AppUsers => Set<AppUser>();
    public DbSet<CompanyUser> CompanyUsers => Set<CompanyUser>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<SupplierDocument> SupplierDocuments => Set<SupplierDocument>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<ImportRow> ImportRows => Set<ImportRow>();
    public DbSet<ImportRowIssue> ImportRowIssues => Set<ImportRowIssue>();
    public DbSet<StockSnapshot> StockSnapshots => Set<StockSnapshot>();
    public DbSet<SalesRecord> SalesRecords => Set<SalesRecord>();
    public DbSet<Recommendation> Recommendations => Set<Recommendation>();
    public DbSet<RecommendationInputBatch> RecommendationInputBatches => Set<RecommendationInputBatch>();
    public DbSet<RecommendationItem> RecommendationItems => Set<RecommendationItem>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<PasswordReset> PasswordResets => Set<PasswordReset>();

    /// <summary>
    /// SQLite has no decimal type and refuses to aggregate decimals in SQL. This conversion is only for
    /// the SQLite verification run; SQL Server keeps exact decimal(18,3) and decimal(18,4) columns.
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite only: it has no decimal type and will not aggregate decimals in SQL. SQL Server keeps
        // decimal(18,x) and PostgreSQL keeps numeric(18,x), so both stay exact.
        if (!Database.IsSqlServer() && !Database.IsNpgsql())
        {
            configurationBuilder.Properties<decimal>().HaveConversion<double>();
            configurationBuilder.Properties<decimal?>().HaveConversion<double?>();
        }

        if (Database.IsNpgsql())
        {
            // Timestamps in this application are business wall-clock values (the company's time zone is
            // Africa/Cairo), not instants, so they are stored as "timestamp without time zone". Npgsql 8
            // refuses any other Kind there, and this code base mixes UtcNow with values parsed out of CSV
            // files, so the Kind is normalised on the way in and out. SQL Server stores the same values in
            // datetime2, which carries no Kind at all.
            configurationBuilder.Properties<DateTime>()
                .HaveColumnType("timestamp without time zone")
                .HaveConversion<WallClockConverter>();
            configurationBuilder.Properties<DateTime?>()
                .HaveColumnType("timestamp without time zone")
                .HaveConversion<WallClockConverter>();
        }
    }

    private static void AsEnum<TEnum>(PropertyBuilder<TEnum> p) where TEnum : struct, Enum
        => p.HasConversion<string>().HasColumnType("varchar(30)");

    private static void AsEnum<TEnum>(PropertyBuilder<TEnum?> p) where TEnum : struct, Enum
        => p.HasConversion<string>().HasColumnType("varchar(30)");

    /// <summary>
    /// Check constraint text is written once with double-quoted identifiers, which PostgreSQL needs because
    /// it folds unquoted names to lower case. SQL Server gets the same expression with [brackets].
    /// </summary>
    private static string Ck(string expression, bool sql)
        => sql ? Regex.Replace(expression, "\"([A-Za-z_][A-Za-z0-9_]*)\"", "[$1]") : expression;

    /// <summary>SQL Server uses rowversion; other providers get a plain concurrency token.</summary>
    private static void RowVersion(PropertyBuilder<byte[]> p, bool sql)
    {
        if (sql) p.IsRowVersion();
        else { p.IsConcurrencyToken(); p.ValueGeneratedNever(); }
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        var sql = Database.IsSqlServer();
        var pg = Database.IsNpgsql();
        // SQL Server tables live in dbo. PostgreSQL uses the default schema (public).
        string? schema = sql ? "dbo" : null;
        var qty = (18, 3);
        var cost = (18, 4);
        var money = (18, 2);
        var rate = (18, 6);

        // ---------- tenancy and identity ----------

        b.Entity<Company>(e =>
        {
            e.ToTable("Company", schema, t =>
            {
                if (!sql && !pg) return;
                if (sql) t.HasCheckConstraint("CK_Company_CurrencyCode", Ck("\"CurrencyCode\" NOT LIKE '%[^A-Z]%' AND LEN(\"CurrencyCode\") = 3", sql));
                else t.HasCheckConstraint("CK_Company_CurrencyCode", Ck("\"CurrencyCode\" ~ '^[A-Z]{3}$'", sql));
                t.HasCheckConstraint("CK_Company_DefaultLeadTimeDays", Ck("\"DefaultLeadTimeDays\" IS NULL OR \"DefaultLeadTimeDays\" BETWEEN 0 AND 365", sql));
            });
            e.HasKey(x => x.CompanyId);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.CurrencyCode).HasColumnType("char(3)").HasDefaultValue("EGP").IsRequired();
            e.Property(x => x.TimeZoneId).HasMaxLength(64).HasDefaultValue("Africa/Cairo").IsRequired();
            e.Property(x => x.IsActive).HasDefaultValue(true);
            RowVersion(e.Property(x => x.RowVersion), sql);
        });

        b.Entity<AppUser>(e =>
        {
            e.ToTable("AppUser", schema);
            e.HasKey(x => x.UserId);
            e.Property(x => x.Email).HasMaxLength(256).IsRequired();
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(150).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(512);
            e.Property(x => x.IsActive).HasDefaultValue(true);
            e.Property(x => x.FailedLoginCount).HasDefaultValue((short)0);
            RowVersion(e.Property(x => x.RowVersion), sql);
        });

        b.Entity<CompanyUser>(e =>
        {
            e.ToTable("CompanyUser", schema);
            e.HasKey(x => new { x.CompanyId, x.UserId });
            AsEnum(e.Property(x => x.Role));
            e.Property(x => x.IsActive).HasDefaultValue(true);
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.UserId);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        // ---------- documents the assistant may read ----------
        // Kept apart from every inventory table on purpose: a chunk of a supplier PDF can never feed a
        // stock figure, because no stock endpoint reads these tables.

        b.Entity<SupplierDocument>(e =>
        {
            e.ToTable("SupplierDocument", schema);
            e.HasKey(x => x.SupplierDocumentId);
            e.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(120).IsRequired();
            e.Property(x => x.EmbeddingModel).HasMaxLength(60);
            e.HasIndex(x => new { x.CompanyId, x.UploadedAt });
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<DocumentChunk>(e =>
        {
            e.ToTable("DocumentChunk", schema);
            e.HasKey(x => x.DocumentChunkId);
            e.Property(x => x.Content).IsRequired();
            e.Property(x => x.Embedding).HasColumnType("double precision[]");
            e.HasIndex(x => new { x.CompanyId, x.SupplierDocumentId });
            e.HasOne(x => x.Document).WithMany().HasForeignKey(x => x.SupplierDocumentId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        // ---------- master data ----------

        b.Entity<Warehouse>(e =>
        {
            e.ToTable("Warehouse", schema);
            e.HasKey(x => x.WarehouseId);
            e.HasAlternateKey(x => new { x.CompanyId, x.WarehouseId });
            e.Property(x => x.Code).HasMaxLength(30).IsRequired();
            e.Property(x => x.Name).HasMaxLength(150).IsRequired();
            e.Property(x => x.IsActive).HasDefaultValue(true);
            RowVersion(e.Property(x => x.RowVersion), sql);
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<Product>(e =>
        {
            e.ToTable("Product", schema, t =>
            {
                if (!sql && !pg) return;
                t.HasCheckConstraint("CK_Product_LeadTimeDays", Ck("\"LeadTimeDays\" IS NULL OR \"LeadTimeDays\" BETWEEN 0 AND 365", sql));
            });
            e.HasKey(x => x.ProductId);
            e.HasAlternateKey(x => new { x.CompanyId, x.ProductId });
            e.Property(x => x.Sku).HasMaxLength(50).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Barcode).HasMaxLength(50);
            e.Property(x => x.Category).HasMaxLength(100);
            e.Property(x => x.UnitOfMeasure).HasMaxLength(30).IsRequired();
            e.Property(x => x.PreferredSupplierName).HasMaxLength(200);
            e.Property(x => x.IsActive).HasDefaultValue(true);
            RowVersion(e.Property(x => x.RowVersion), sql);
            e.HasIndex(x => new { x.CompanyId, x.Sku }).IsUnique();
            if (sql) e.HasIndex(x => new { x.CompanyId, x.Barcode }).HasFilter("[Barcode] IS NOT NULL");
            else if (pg) e.HasIndex(x => new { x.CompanyId, x.Barcode }).HasFilter("\"Barcode\" IS NOT NULL");
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.CreatedByImportBatch).WithMany().HasForeignKey(x => x.CreatedByImportBatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        // ---------- import pipeline ----------

        b.Entity<ImportBatch>(e =>
        {
            e.ToTable("ImportBatch", schema, t =>
            {
                if (!sql && !pg) return;
                t.HasCheckConstraint("CK_ImportBatch_ImportType", Ck("\"ImportType\" IN ('Stock','Sales')", sql));
                t.HasCheckConstraint("CK_ImportBatch_SourceFormat", Ck("\"SourceFormat\" IN ('CSV','XLSX')", sql));
                t.HasCheckConstraint("CK_ImportBatch_Status", Ck("\"Status\" IN ('Uploaded','Validated','Committed','Discarded','Failed','Superseded','Reverted')", sql));
                t.HasCheckConstraint("CK_ImportBatch_Period", Ck("\"PeriodStart\" IS NULL OR \"PeriodEnd\" IS NULL OR \"PeriodStart\" <= \"PeriodEnd\"", sql));
                t.HasCheckConstraint("CK_ImportBatch_CommitColumns", Ck("(\"CommittedByUserId\" IS NULL AND \"CommittedAt\" IS NULL) OR (\"CommittedByUserId\" IS NOT NULL AND \"CommittedAt\" IS NOT NULL)", sql));
            });
            e.HasKey(x => x.ImportBatchId);
            e.HasAlternateKey(x => new { x.CompanyId, x.ImportBatchId });
            AsEnum(e.Property(x => x.ImportType));
            AsEnum(e.Property(x => x.SourceFormat));
            AsEnum(e.Property(x => x.Status));
            e.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            e.Property(x => x.FileSha256).HasColumnType(sql ? "binary(32)" : "bytea").IsRequired();
            e.Property(x => x.RevertReason).HasMaxLength(500);
            RowVersion(e.Property(x => x.RowVersion), sql);
            if (sql)
            {
                e.HasIndex(x => new { x.CompanyId, x.ImportType, x.FileSha256 })
                    .IsUnique()
                    .HasFilter("[Status] IN ('Uploaded','Validated','Committed')");
            }
            else if (pg)
            {
                e.HasIndex(x => new { x.CompanyId, x.ImportType, x.FileSha256 })
                    .IsUnique()
                    .HasFilter("\"Status\" IN ('Uploaded','Validated','Committed')");
            }
            e.HasIndex(x => new { x.CompanyId, x.ImportType, x.UploadedAt });
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.UploadedBy).WithMany().HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<ImportRow>(e =>
        {
            e.ToTable("ImportRow", schema, t =>
            {
                if (!sql && !pg) return;
                if (sql) t.HasCheckConstraint("CK_ImportRow_RawData", Ck("ISJSON(\"RawData\") = 1", sql));
                else t.HasCheckConstraint("CK_ImportRow_RawData", Ck("pg_input_is_valid(\"RawData\", 'json')", sql));
                if (sql) t.HasCheckConstraint("CK_ImportRow_ParsedData", Ck("\"ParsedData\" IS NULL OR ISJSON(\"ParsedData\") = 1", sql));
                else t.HasCheckConstraint("CK_ImportRow_ParsedData", Ck("\"ParsedData\" IS NULL OR pg_input_is_valid(\"ParsedData\", 'json')", sql));
                t.HasCheckConstraint("CK_ImportRow_Status", Ck("\"Status\" IN ('Pending','Valid','Warning','Error')", sql));
            });
            e.HasKey(x => x.ImportRowId);
            e.HasAlternateKey(x => new { x.CompanyId, x.ImportRowId });
            e.Property(x => x.RawData).HasColumnType(sql ? "nvarchar(max)" : "text").IsRequired();
            e.Property(x => x.ParsedData).HasColumnType(sql ? "nvarchar(max)" : "text");
            e.Property(x => x.RowHash).HasColumnType(sql ? "binary(32)" : "bytea");
            AsEnum(e.Property(x => x.Status));
            e.HasIndex(x => new { x.ImportBatchId, x.RowNumber }).IsUnique();
            e.HasIndex(x => new { x.ImportBatchId, x.Status });
            e.HasOne(x => x.ImportBatch).WithMany().HasForeignKey(x => new { x.CompanyId, x.ImportBatchId })
                .HasPrincipalKey(x => new { x.CompanyId, x.ImportBatchId }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<ImportRowIssue>(e =>
        {
            e.ToTable("ImportRowIssue", schema, t =>
            {
                if (!sql && !pg) return;
                t.HasCheckConstraint("CK_ImportRowIssue_Severity", Ck("\"Severity\" IN ('Error','Warning','Info')", sql));
            });
            e.HasKey(x => x.ImportRowIssueId);
            AsEnum(e.Property(x => x.Severity));
            e.Property(x => x.Code).HasMaxLength(50).IsRequired();
            e.Property(x => x.FieldName).HasMaxLength(60);
            e.Property(x => x.OriginalValue).HasMaxLength(200);
            e.Property(x => x.Message).HasMaxLength(500).IsRequired();
            e.HasIndex(x => new { x.ImportBatchId, x.Severity, x.Code });
            e.HasIndex(x => x.ImportRowId);
            e.HasOne(x => x.ImportBatch).WithMany().HasForeignKey(x => x.ImportBatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        // ---------- source facts ----------

        b.Entity<StockSnapshot>(e =>
        {
            e.ToTable("StockSnapshot", schema, t =>
            {
                if (!sql && !pg) return;
                t.HasCheckConstraint("CK_StockSnapshot_RecordStatus", Ck("\"RecordStatus\" IN ('Active','Superseded','Reverted')", sql));
                t.HasCheckConstraint("CK_StockSnapshot_OnOrder", Ck("\"QuantityOnOrder\" IS NULL OR \"QuantityOnOrder\" >= 0", sql));
                t.HasCheckConstraint("CK_StockSnapshot_UnitCost", Ck("\"UnitCost\" IS NULL OR \"UnitCost\" >= 0", sql));
                t.HasCheckConstraint("CK_StockSnapshot_MinStockQty", Ck("\"MinStockQty\" IS NULL OR \"MinStockQty\" >= 0", sql));
            });
            e.HasKey(x => x.StockSnapshotId);
            e.HasAlternateKey(x => new { x.CompanyId, x.StockSnapshotId });
            e.Property(x => x.AsOfDate).HasColumnType("date");
            e.Property(x => x.QuantityOnHand).HasPrecision(qty.Item1, qty.Item2);
            e.Property(x => x.QuantityOnOrder).HasPrecision(qty.Item1, qty.Item2);
            e.Property(x => x.UnitCost).HasPrecision(cost.Item1, cost.Item2);
            e.Property(x => x.MinStockQty).HasPrecision(qty.Item1, qty.Item2);
            AsEnum(e.Property(x => x.RecordStatus));
            e.HasIndex(x => x.ImportRowId).IsUnique();
            if (sql)
            {
                e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.ProductId, x.AsOfDate })
                    .IsUnique()
                    .HasFilter("[RecordStatus] = 'Active'");
                SqlServerIndexBuilderExtensions.IncludeProperties(
                    e.HasIndex(x => new { x.CompanyId, x.ProductId, x.WarehouseId, x.AsOfDate })
                        .HasFilter("[RecordStatus] = 'Active'"),
                    x => new { x.QuantityOnHand, x.QuantityOnOrder });
            }
            else if (pg)
            {
                e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.ProductId, x.AsOfDate })
                    .IsUnique()
                    .HasFilter("\"RecordStatus\" = 'Active'");
                e.HasIndex(x => new { x.CompanyId, x.ProductId, x.WarehouseId, x.AsOfDate })
                    .HasFilter("\"RecordStatus\" = 'Active'");
            }
            e.HasIndex(x => x.ImportBatchId);
            e.HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => new { x.CompanyId, x.WarehouseId })
                .HasPrincipalKey(x => new { x.CompanyId, x.WarehouseId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => new { x.CompanyId, x.ProductId })
                .HasPrincipalKey(x => new { x.CompanyId, x.ProductId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ImportRow>().WithMany().HasForeignKey(x => x.ImportRowId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<SalesRecord>(e =>
        {
            e.ToTable("SalesRecord", schema, t =>
            {
                if (!sql && !pg) return;
                t.HasCheckConstraint("CK_SalesRecord_RecordStatus", Ck("\"RecordStatus\" IN ('Active','Superseded','Reverted')", sql));
                t.HasCheckConstraint("CK_SalesRecord_Quantity", Ck("\"Quantity\" <> 0", sql));
                t.HasCheckConstraint("CK_SalesRecord_LineNumber", Ck("\"DocumentNumber\" IS NULL OR \"LineNumber\" IS NOT NULL", sql));
            });
            e.HasKey(x => x.SalesRecordId);
            e.Property(x => x.SaleDate).HasColumnType("date");
            e.Property(x => x.Quantity).HasPrecision(qty.Item1, qty.Item2);
            e.Property(x => x.NetAmount).HasPrecision(money.Item1, money.Item2);
            e.Property(x => x.DocumentNumber).HasMaxLength(50);
            AsEnum(e.Property(x => x.RecordStatus));
            e.HasIndex(x => x.ImportRowId).IsUnique();
            if (sql)
            {
                e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.DocumentNumber, x.LineNumber })
                    .IsUnique()
                    .HasFilter("[RecordStatus] = 'Active' AND [DocumentNumber] IS NOT NULL AND [LineNumber] IS NOT NULL");
                SqlServerIndexBuilderExtensions.IncludeProperties(
                    e.HasIndex(x => new { x.CompanyId, x.ProductId, x.WarehouseId, x.SaleDate })
                        .HasFilter("[RecordStatus] = 'Active'"),
                    x => new { x.Quantity, x.NetAmount });
            }
            else if (pg)
            {
                e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.DocumentNumber, x.LineNumber })
                    .IsUnique()
                    .HasFilter("\"RecordStatus\" = 'Active' AND \"DocumentNumber\" IS NOT NULL AND \"LineNumber\" IS NOT NULL");
                e.HasIndex(x => new { x.CompanyId, x.ProductId, x.WarehouseId, x.SaleDate })
                    .HasFilter("\"RecordStatus\" = 'Active'");
            }
            e.HasIndex(x => x.ImportBatchId);
            e.HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => new { x.CompanyId, x.WarehouseId })
                .HasPrincipalKey(x => new { x.CompanyId, x.WarehouseId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => new { x.CompanyId, x.ProductId })
                .HasPrincipalKey(x => new { x.CompanyId, x.ProductId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ImportRow>().WithMany().HasForeignKey(x => x.ImportRowId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        // ---------- calculated results ----------

        b.Entity<Recommendation>(e =>
        {
            e.ToTable("Recommendation", schema, t =>
            {
                if (!sql && !pg) return;
                t.HasCheckConstraint("CK_Recommendation_Status", Ck("\"Status\" IN ('Draft','Approved','Rejected','Superseded')", sql));
                t.HasCheckConstraint("CK_Recommendation_Window", Ck("\"SalesWindowStart\" <= \"SalesWindowEnd\"", sql));
                t.HasCheckConstraint("CK_Recommendation_Decided", Ck("(\"Status\" NOT IN ('Approved','Rejected')) OR (\"DecidedByUserId\" IS NOT NULL AND \"DecidedAt\" IS NOT NULL)", sql));
                if (sql) t.HasCheckConstraint("CK_Recommendation_Parameters", Ck("ISJSON(\"ParametersJson\") = 1", sql));
            });
            e.HasKey(x => x.RecommendationId);
            e.HasAlternateKey(x => new { x.CompanyId, x.RecommendationId });
            AsEnum(e.Property(x => x.Status));
            e.Property(x => x.StockAsOfDate).HasColumnType("date");
            e.Property(x => x.SalesWindowStart).HasColumnType("date");
            e.Property(x => x.SalesWindowEnd).HasColumnType("date");
            e.Property(x => x.CalculationVersion).HasMaxLength(20).IsRequired();
            e.Property(x => x.ParametersJson).HasColumnType(sql ? "nvarchar(max)" : "text").IsRequired();
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            RowVersion(e.Property(x => x.RowVersion), sql);
            e.HasIndex(x => new { x.CompanyId, x.GeneratedAt });
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Recommendation>().WithMany().HasForeignKey(x => x.SupersededByRecommendationId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<RecommendationInputBatch>(e =>
        {
            e.ToTable("RecommendationInputBatch", schema);
            e.HasKey(x => new { x.RecommendationId, x.ImportBatchId });
            e.HasOne(x => x.Recommendation).WithMany().HasForeignKey(x => new { x.CompanyId, x.RecommendationId })
                .HasPrincipalKey(x => new { x.CompanyId, x.RecommendationId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ImportBatch).WithMany().HasForeignKey(x => new { x.CompanyId, x.ImportBatchId })
                .HasPrincipalKey(x => new { x.CompanyId, x.ImportBatchId }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<RecommendationItem>(e =>
        {
            e.ToTable("RecommendationItem", schema, t =>
            {
                if (!sql && !pg) return;
                t.HasCheckConstraint("CK_RecommendationItem_FindingType", Ck("\"FindingType\" IN ('StockoutRisk','Overstock','SlowMover','InsufficientData')", sql));
                t.HasCheckConstraint("CK_RecommendationItem_Confidence", Ck("\"ConfidenceLevel\" IS NULL OR \"ConfidenceLevel\" IN ('High','Medium','Low')", sql));
                t.HasCheckConstraint("CK_RecommendationItem_Decision", Ck("\"DecisionStatus\" IN ('Pending','Accepted','Modified','Rejected')", sql));
                t.HasCheckConstraint("CK_RecommendationItem_LeadTimeSource", Ck("\"LeadTimeSource\" IS NULL OR \"LeadTimeSource\" IN ('Product','CompanyDefault')", sql));
                t.HasCheckConstraint("CK_RecommendationItem_ExplanationSource", Ck("\"ExplanationSource\" IS NULL OR \"ExplanationSource\" IN ('Template','AI')", sql));
                t.HasCheckConstraint("CK_RecommendationItem_SuggestedOrderQty", Ck("\"SuggestedOrderQty\" IS NULL OR \"SuggestedOrderQty\" >= 0", sql));
                t.HasCheckConstraint("CK_RecommendationItem_ApprovedQuantity", Ck("\"ApprovedQuantity\" IS NULL OR \"ApprovedQuantity\" >= 0", sql));
                if (sql) t.HasCheckConstraint("CK_RecommendationItem_Trace", Ck("ISJSON(\"CalculationTraceJson\") = 1", sql));
            });
            e.HasKey(x => x.RecommendationItemId);
            AsEnum(e.Property(x => x.FindingType));
            AsEnum(e.Property(x => x.ConfidenceLevel));
            AsEnum(e.Property(x => x.DecisionStatus));
            AsEnum(e.Property(x => x.ExplanationSource));
            e.Property(x => x.QuantityOnHand).HasPrecision(qty.Item1, qty.Item2);
            e.Property(x => x.QuantityOnOrder).HasPrecision(qty.Item1, qty.Item2);
            e.Property(x => x.SalesQtyInWindow).HasPrecision(qty.Item1, qty.Item2);
            e.Property(x => x.AvgDailySales).HasPrecision(rate.Item1, rate.Item2);
            e.Property(x => x.DaysOfCover).HasPrecision(10, 2);
            e.Property(x => x.ReorderPointQty).HasPrecision(qty.Item1, qty.Item2);
            e.Property(x => x.SuggestedOrderQty).HasPrecision(qty.Item1, qty.Item2);
            e.Property(x => x.ApprovedQuantity).HasPrecision(qty.Item1, qty.Item2);
            e.Property(x => x.LeadTimeSource).HasMaxLength(15);
            e.Property(x => x.LimitationsText).HasMaxLength(500);
            e.Property(x => x.CalculationTraceJson).HasColumnType(sql ? "nvarchar(max)" : "text").IsRequired();
            e.Property(x => x.ExplanationText).HasColumnType(sql ? "nvarchar(max)" : "text");
            e.Property(x => x.ExplanationModel).HasMaxLength(100);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            RowVersion(e.Property(x => x.RowVersion), sql);
            e.HasIndex(x => new { x.RecommendationId, x.WarehouseId, x.ProductId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.ProductId });
            e.HasIndex(x => new { x.RecommendationId, x.FindingType, x.DecisionStatus });
            e.HasOne(x => x.Recommendation).WithMany().HasForeignKey(x => new { x.CompanyId, x.RecommendationId })
                .HasPrincipalKey(x => new { x.CompanyId, x.RecommendationId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => new { x.CompanyId, x.WarehouseId })
                .HasPrincipalKey(x => new { x.CompanyId, x.WarehouseId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => new { x.CompanyId, x.ProductId })
                .HasPrincipalKey(x => new { x.CompanyId, x.ProductId }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        // ---------- audit ----------

        // A reset code belongs to a user, not to a company, so it has no tenant filter: the endpoints
        // that touch it are either anonymous (redeeming a code) or owner-only and scoped by membership.
        b.Entity<PasswordReset>(e =>
        {
            e.ToTable("PasswordReset", schema);
            e.HasKey(x => x.PasswordResetId);
            e.Property(x => x.CodeHash).HasMaxLength(512).IsRequired();
            e.Property(x => x.FailedAttempts).HasDefaultValue((short)0);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.ExpiresAt });
        });

        b.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLog", schema, t =>
            {
                if (!sql && !pg) return;
                t.HasCheckConstraint("CK_AuditLog_ActorType", Ck("\"ActorType\" IN ('User','System','AI')", sql));
                if (sql) t.HasCheckConstraint("CK_AuditLog_Details", Ck("\"DetailsJson\" IS NULL OR ISJSON(\"DetailsJson\") = 1", sql));
                else t.HasCheckConstraint("CK_AuditLog_Details", Ck("\"DetailsJson\" IS NULL OR pg_input_is_valid(\"DetailsJson\", 'json')", sql));
            });
            e.HasKey(x => x.AuditLogId);
            AsEnum(e.Property(x => x.ActorType));
            e.Property(x => x.EventType).HasMaxLength(60).IsRequired();
            e.Property(x => x.EntityType).HasMaxLength(40);
            e.Property(x => x.DetailsJson).HasColumnType(sql ? "nvarchar(max)" : "text");
            e.Property(x => x.IpAddress).HasMaxLength(45);
            e.HasIndex(x => new { x.CompanyId, x.OccurredAt });
            e.HasIndex(x => new { x.CompanyId, x.EntityType, x.EntityId, x.OccurredAt });
            e.HasIndex(x => new { x.ActorUserId, x.OccurredAt });
        });
    }
}

/// <summary>
/// Stores a DateTime as a wall-clock value: the Kind is dropped on the way in and comes back as
/// Unspecified. Used only for PostgreSQL, where "timestamp without time zone" demands it.
/// </summary>
public sealed class WallClockConverter : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>
{
    public WallClockConverter() : base(
        value => DateTime.SpecifyKind(value, DateTimeKind.Unspecified),
        value => DateTime.SpecifyKind(value, DateTimeKind.Unspecified))
    {
    }
}
