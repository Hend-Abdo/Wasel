using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wasel.Api.Domain;

namespace Wasel.Api.Data;

/// <summary>
/// The Wasel schema: fourteen tables, one shared database, CompanyId on every tenant table.
/// Provider specific details (column types, ISJSON checks, filtered indexes, rowversion) are applied
/// only when the provider is SQL Server. The model stays loadable on SQLite so the import pipeline can
/// be exercised without a SQL Server instance; see docs/SQL_LOAD.md.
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
    public DbSet<ImportRow> ImportRows => Set<ImportRow>();
    public DbSet<ImportRowIssue> ImportRowIssues => Set<ImportRowIssue>();
    public DbSet<StockSnapshot> StockSnapshots => Set<StockSnapshot>();
    public DbSet<SalesRecord> SalesRecords => Set<SalesRecord>();
    public DbSet<Recommendation> Recommendations => Set<Recommendation>();
    public DbSet<RecommendationInputBatch> RecommendationInputBatches => Set<RecommendationInputBatch>();
    public DbSet<RecommendationItem> RecommendationItems => Set<RecommendationItem>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>
    /// SQLite has no decimal type and refuses to aggregate decimals in SQL. This conversion is only for
    /// the SQLite verification run; SQL Server keeps exact decimal(18,3) and decimal(18,4) columns.
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        if (!Database.IsSqlServer())
        {
            configurationBuilder.Properties<decimal>().HaveConversion<double>();
            configurationBuilder.Properties<decimal?>().HaveConversion<double?>();
        }
    }

    private static void AsEnum<TEnum>(PropertyBuilder<TEnum> p) where TEnum : struct, Enum
        => p.HasConversion<string>().HasColumnType("varchar(30)");

    private static void AsEnum<TEnum>(PropertyBuilder<TEnum?> p) where TEnum : struct, Enum
        => p.HasConversion<string>().HasColumnType("varchar(30)");

    /// <summary>SQL Server uses rowversion; other providers get a plain concurrency token.</summary>
    private static void RowVersion(PropertyBuilder<byte[]> p, bool sql)
    {
        if (sql) p.IsRowVersion();
        else { p.IsConcurrencyToken(); p.ValueGeneratedNever(); }
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        // SQL Server is the target. SQLite support exists only so the loader can be proven here.
        var sql = Database.IsSqlServer();
        var qty = (18, 3);
        var cost = (18, 4);
        var money = (18, 2);
        var rate = (18, 6);

        // ---------- tenancy and identity ----------

        b.Entity<Company>(e =>
        {
            e.ToTable("Company", "dbo", t =>
            {
                    if (!sql) return;
                t.HasCheckConstraint("CK_Company_CurrencyCode", "CurrencyCode NOT LIKE '%[^A-Z]%' AND LEN(CurrencyCode) = 3");
                t.HasCheckConstraint("CK_Company_DefaultLeadTimeDays", "DefaultLeadTimeDays IS NULL OR DefaultLeadTimeDays BETWEEN 0 AND 365");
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
            e.ToTable("AppUser", "dbo");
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
            e.ToTable("CompanyUser", "dbo");
            e.HasKey(x => new { x.CompanyId, x.UserId });
            AsEnum(e.Property(x => x.Role));
            e.Property(x => x.IsActive).HasDefaultValue(true);
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.UserId);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        // ---------- master data ----------

        b.Entity<Warehouse>(e =>
        {
            e.ToTable("Warehouse", "dbo");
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
            e.ToTable("Product", "dbo", t =>
            {
                    if (!sql) return;
                t.HasCheckConstraint("CK_Product_LeadTimeDays", "LeadTimeDays IS NULL OR LeadTimeDays BETWEEN 0 AND 365");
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
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.CreatedByImportBatch).WithMany().HasForeignKey(x => x.CreatedByImportBatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        // ---------- import pipeline ----------

        b.Entity<ImportBatch>(e =>
        {
            e.ToTable("ImportBatch", "dbo", t =>
            {
                    if (!sql) return;
                t.HasCheckConstraint("CK_ImportBatch_ImportType", "ImportType IN ('Stock','Sales')");
                t.HasCheckConstraint("CK_ImportBatch_SourceFormat", "SourceFormat IN ('CSV','XLSX')");
                t.HasCheckConstraint("CK_ImportBatch_Status", "Status IN ('Uploaded','Validated','Committed','Discarded','Failed','Superseded','Reverted')");
                t.HasCheckConstraint("CK_ImportBatch_Period", "PeriodStart IS NULL OR PeriodEnd IS NULL OR PeriodStart <= PeriodEnd");
                t.HasCheckConstraint("CK_ImportBatch_CommitColumns", "(CommittedByUserId IS NULL AND CommittedAt IS NULL) OR (CommittedByUserId IS NOT NULL AND CommittedAt IS NOT NULL)");
            });
            e.HasKey(x => x.ImportBatchId);
            e.HasAlternateKey(x => new { x.CompanyId, x.ImportBatchId });
            AsEnum(e.Property(x => x.ImportType));
            AsEnum(e.Property(x => x.SourceFormat));
            AsEnum(e.Property(x => x.Status));
            e.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            e.Property(x => x.FileSha256).HasColumnType("binary(32)").IsRequired();
            e.Property(x => x.RevertReason).HasMaxLength(500);
            RowVersion(e.Property(x => x.RowVersion), sql);
            if (sql)
            {
                e.HasIndex(x => new { x.CompanyId, x.ImportType, x.FileSha256 })
                    .IsUnique()
                    .HasFilter("[Status] IN ('Uploaded','Validated','Committed')");
            }
            e.HasIndex(x => new { x.CompanyId, x.ImportType, x.UploadedAt });
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.UploadedBy).WithMany().HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<ImportRow>(e =>
        {
            e.ToTable("ImportRow", "dbo", t =>
            {
                    if (!sql) return;
                if (sql) t.HasCheckConstraint("CK_ImportRow_RawData", "ISJSON(RawData) = 1");
                if (sql) t.HasCheckConstraint("CK_ImportRow_ParsedData", "ParsedData IS NULL OR ISJSON(ParsedData) = 1");
                t.HasCheckConstraint("CK_ImportRow_Status", "Status IN ('Pending','Valid','Warning','Error')");
            });
            e.HasKey(x => x.ImportRowId);
            e.HasAlternateKey(x => new { x.CompanyId, x.ImportRowId });
            e.Property(x => x.RawData).HasColumnType(sql ? "nvarchar(max)" : "text").IsRequired();
            e.Property(x => x.ParsedData).HasColumnType(sql ? "nvarchar(max)" : "text");
            e.Property(x => x.RowHash).HasColumnType("binary(32)");
            AsEnum(e.Property(x => x.Status));
            e.HasIndex(x => new { x.ImportBatchId, x.RowNumber }).IsUnique();
            e.HasIndex(x => new { x.ImportBatchId, x.Status });
            e.HasOne(x => x.ImportBatch).WithMany().HasForeignKey(x => new { x.CompanyId, x.ImportBatchId })
                .HasPrincipalKey(x => new { x.CompanyId, x.ImportBatchId }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<ImportRowIssue>(e =>
        {
            e.ToTable("ImportRowIssue", "dbo", t =>
            {
                    if (!sql) return;
                t.HasCheckConstraint("CK_ImportRowIssue_Severity", "Severity IN ('Error','Warning','Info')");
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
            e.ToTable("StockSnapshot", "dbo", t =>
            {
                    if (!sql) return;
                t.HasCheckConstraint("CK_StockSnapshot_RecordStatus", "RecordStatus IN ('Active','Superseded','Reverted')");
                t.HasCheckConstraint("CK_StockSnapshot_OnOrder", "QuantityOnOrder IS NULL OR QuantityOnOrder >= 0");
                t.HasCheckConstraint("CK_StockSnapshot_UnitCost", "UnitCost IS NULL OR UnitCost >= 0");
                t.HasCheckConstraint("CK_StockSnapshot_MinStockQty", "MinStockQty IS NULL OR MinStockQty >= 0");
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
                e.HasIndex(x => new { x.CompanyId, x.ProductId, x.WarehouseId, x.AsOfDate })
                    .HasFilter("[RecordStatus] = 'Active'")
                    .IncludeProperties(x => new { x.QuantityOnHand, x.QuantityOnOrder });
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
            e.ToTable("SalesRecord", "dbo", t =>
            {
                    if (!sql) return;
                t.HasCheckConstraint("CK_SalesRecord_RecordStatus", "RecordStatus IN ('Active','Superseded','Reverted')");
                t.HasCheckConstraint("CK_SalesRecord_Quantity", "Quantity <> 0");
                t.HasCheckConstraint("CK_SalesRecord_LineNumber", "DocumentNumber IS NULL OR LineNumber IS NOT NULL");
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
                e.HasIndex(x => new { x.CompanyId, x.ProductId, x.WarehouseId, x.SaleDate })
                    .HasFilter("[RecordStatus] = 'Active'")
                    .IncludeProperties(x => new { x.Quantity, x.NetAmount });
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
            e.ToTable("Recommendation", "dbo", t =>
            {
                    if (!sql) return;
                t.HasCheckConstraint("CK_Recommendation_Status", "Status IN ('Draft','Approved','Rejected','Superseded')");
                t.HasCheckConstraint("CK_Recommendation_Window", "SalesWindowStart <= SalesWindowEnd");
                t.HasCheckConstraint("CK_Recommendation_Decided", "(Status NOT IN ('Approved','Rejected')) OR (DecidedByUserId IS NOT NULL AND DecidedAt IS NOT NULL)");
                if (sql) t.HasCheckConstraint("CK_Recommendation_Parameters", "ISJSON(ParametersJson) = 1");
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
            e.ToTable("RecommendationInputBatch", "dbo");
            e.HasKey(x => new { x.RecommendationId, x.ImportBatchId });
            e.HasOne(x => x.Recommendation).WithMany().HasForeignKey(x => new { x.CompanyId, x.RecommendationId })
                .HasPrincipalKey(x => new { x.CompanyId, x.RecommendationId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ImportBatch).WithMany().HasForeignKey(x => new { x.CompanyId, x.ImportBatchId })
                .HasPrincipalKey(x => new { x.CompanyId, x.ImportBatchId }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => TenantCompanyId == 0 || x.CompanyId == TenantCompanyId);
        });

        b.Entity<RecommendationItem>(e =>
        {
            e.ToTable("RecommendationItem", "dbo", t =>
            {
                    if (!sql) return;
                t.HasCheckConstraint("CK_RecommendationItem_FindingType", "FindingType IN ('StockoutRisk','Overstock','SlowMover','InsufficientData')");
                t.HasCheckConstraint("CK_RecommendationItem_Confidence", "ConfidenceLevel IS NULL OR ConfidenceLevel IN ('High','Medium','Low')");
                t.HasCheckConstraint("CK_RecommendationItem_Decision", "DecisionStatus IN ('Pending','Accepted','Modified','Rejected')");
                t.HasCheckConstraint("CK_RecommendationItem_LeadTimeSource", "LeadTimeSource IS NULL OR LeadTimeSource IN ('Product','CompanyDefault')");
                t.HasCheckConstraint("CK_RecommendationItem_ExplanationSource", "ExplanationSource IS NULL OR ExplanationSource IN ('Template','AI')");
                t.HasCheckConstraint("CK_RecommendationItem_SuggestedOrderQty", "SuggestedOrderQty IS NULL OR SuggestedOrderQty >= 0");
                t.HasCheckConstraint("CK_RecommendationItem_ApprovedQuantity", "ApprovedQuantity IS NULL OR ApprovedQuantity >= 0");
                if (sql) t.HasCheckConstraint("CK_RecommendationItem_Trace", "ISJSON(CalculationTraceJson) = 1");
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

        b.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLog", "dbo", t =>
            {
                    if (!sql) return;
                t.HasCheckConstraint("CK_AuditLog_ActorType", "ActorType IN ('User','System','AI')");
                if (sql) t.HasCheckConstraint("CK_AuditLog_Details", "DetailsJson IS NULL OR ISJSON(DetailsJson) = 1");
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
