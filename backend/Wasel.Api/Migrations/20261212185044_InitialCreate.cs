using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wasel.Api.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "dbo");

            migrationBuilder.CreateTable(
                name: "AppUser",
                schema: "dbo",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    FailedLoginCount = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)0),
                    LockoutEndAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastLoginAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppUser", x => x.UserId);
                });

            migrationBuilder.CreateTable(
                name: "AuditLog",
                schema: "dbo",
                columns: table => new
                {
                    AuditLogId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: true),
                    ActorType = table.Column<string>(type: "varchar(30)", nullable: false),
                    ActorUserId = table.Column<int>(type: "int", nullable: true),
                    EventType = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    EntityId = table.Column<long>(type: "bigint", nullable: true),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IpAddress = table.Column<string>(type: "nvarchar(45)", maxLength: 45, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLog", x => x.AuditLogId);
                    table.CheckConstraint("CK_AuditLog_ActorType", "ActorType IN ('User','System','AI')");
                    table.CheckConstraint("CK_AuditLog_Details", "DetailsJson IS NULL OR ISJSON(DetailsJson) = 1");
                });

            migrationBuilder.CreateTable(
                name: "Company",
                schema: "dbo",
                columns: table => new
                {
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CurrencyCode = table.Column<string>(type: "char(3)", nullable: false, defaultValue: "EGP"),
                    TimeZoneId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "Africa/Cairo"),
                    DefaultLeadTimeDays = table.Column<short>(type: "smallint", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Company", x => x.CompanyId);
                    table.CheckConstraint("CK_Company_CurrencyCode", "CurrencyCode NOT LIKE '%[^A-Z]%' AND LEN(CurrencyCode) = 3");
                    table.CheckConstraint("CK_Company_DefaultLeadTimeDays", "DefaultLeadTimeDays IS NULL OR DefaultLeadTimeDays BETWEEN 0 AND 365");
                });

            migrationBuilder.CreateTable(
                name: "CompanyUser",
                schema: "dbo",
                columns: table => new
                {
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<string>(type: "varchar(30)", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyUser", x => new { x.CompanyId, x.UserId });
                    table.ForeignKey(
                        name: "FK_CompanyUser_AppUser_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AppUser",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyUser_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "dbo",
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ImportBatch",
                schema: "dbo",
                columns: table => new
                {
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    ImportType = table.Column<string>(type: "varchar(30)", nullable: false),
                    SourceFormat = table.Column<string>(type: "varchar(30)", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    FileSha256 = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    Status = table.Column<string>(type: "varchar(30)", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TotalRows = table.Column<int>(type: "int", nullable: false),
                    ValidRows = table.Column<int>(type: "int", nullable: false),
                    WarningRows = table.Column<int>(type: "int", nullable: false),
                    ErrorRows = table.Column<int>(type: "int", nullable: false),
                    UploadedByUserId = table.Column<int>(type: "int", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CommittedByUserId = table.Column<int>(type: "int", nullable: true),
                    CommittedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevertedByUserId = table.Column<int>(type: "int", nullable: true),
                    RevertedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevertReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReplacesImportBatchId = table.Column<long>(type: "bigint", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportBatch", x => x.ImportBatchId);
                    table.UniqueConstraint("AK_ImportBatch_CompanyId_ImportBatchId", x => new { x.CompanyId, x.ImportBatchId });
                    table.CheckConstraint("CK_ImportBatch_CommitColumns", "(CommittedByUserId IS NULL AND CommittedAt IS NULL) OR (CommittedByUserId IS NOT NULL AND CommittedAt IS NOT NULL)");
                    table.CheckConstraint("CK_ImportBatch_ImportType", "ImportType IN ('Stock','Sales')");
                    table.CheckConstraint("CK_ImportBatch_Period", "PeriodStart IS NULL OR PeriodEnd IS NULL OR PeriodStart <= PeriodEnd");
                    table.CheckConstraint("CK_ImportBatch_SourceFormat", "SourceFormat IN ('CSV','XLSX')");
                    table.CheckConstraint("CK_ImportBatch_Status", "Status IN ('Uploaded','Validated','Committed','Discarded','Failed','Superseded','Reverted')");
                    table.ForeignKey(
                        name: "FK_ImportBatch_AppUser_UploadedByUserId",
                        column: x => x.UploadedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AppUser",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ImportBatch_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "dbo",
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Recommendation",
                schema: "dbo",
                columns: table => new
                {
                    RecommendationId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "varchar(30)", nullable: false),
                    StockAsOfDate = table.Column<DateTime>(type: "date", nullable: false),
                    SalesWindowStart = table.Column<DateTime>(type: "date", nullable: false),
                    SalesWindowEnd = table.Column<DateTime>(type: "date", nullable: false),
                    CalculationVersion = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ParametersJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ProductsAnalyzed = table.Column<int>(type: "int", nullable: false),
                    ItemsFlagged = table.Column<int>(type: "int", nullable: false),
                    GeneratedByUserId = table.Column<int>(type: "int", nullable: true),
                    GeneratedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DecidedByUserId = table.Column<int>(type: "int", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DecisionNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SupersededByRecommendationId = table.Column<long>(type: "bigint", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recommendation", x => x.RecommendationId);
                    table.UniqueConstraint("AK_Recommendation_CompanyId_RecommendationId", x => new { x.CompanyId, x.RecommendationId });
                    table.CheckConstraint("CK_Recommendation_Decided", "(Status NOT IN ('Approved','Rejected')) OR (DecidedByUserId IS NOT NULL AND DecidedAt IS NOT NULL)");
                    table.CheckConstraint("CK_Recommendation_Parameters", "ISJSON(ParametersJson) = 1");
                    table.CheckConstraint("CK_Recommendation_Status", "Status IN ('Draft','Approved','Rejected','Superseded')");
                    table.CheckConstraint("CK_Recommendation_Window", "SalesWindowStart <= SalesWindowEnd");
                    table.ForeignKey(
                        name: "FK_Recommendation_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "dbo",
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Recommendation_Recommendation_SupersededByRecommendationId",
                        column: x => x.SupersededByRecommendationId,
                        principalSchema: "dbo",
                        principalTable: "Recommendation",
                        principalColumn: "RecommendationId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Warehouse",
                schema: "dbo",
                columns: table => new
                {
                    WarehouseId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Warehouse", x => x.WarehouseId);
                    table.UniqueConstraint("AK_Warehouse_CompanyId_WarehouseId", x => new { x.CompanyId, x.WarehouseId });
                    table.ForeignKey(
                        name: "FK_Warehouse_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "dbo",
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ImportRow",
                schema: "dbo",
                columns: table => new
                {
                    ImportRowId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    RawData = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ParsedData = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowHash = table.Column<byte[]>(type: "binary(32)", nullable: true),
                    Status = table.Column<string>(type: "varchar(30)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportRow", x => x.ImportRowId);
                    table.UniqueConstraint("AK_ImportRow_CompanyId_ImportRowId", x => new { x.CompanyId, x.ImportRowId });
                    table.CheckConstraint("CK_ImportRow_ParsedData", "ParsedData IS NULL OR ISJSON(ParsedData) = 1");
                    table.CheckConstraint("CK_ImportRow_RawData", "ISJSON(RawData) = 1");
                    table.CheckConstraint("CK_ImportRow_Status", "Status IN ('Pending','Valid','Warning','Error')");
                    table.ForeignKey(
                        name: "FK_ImportRow_ImportBatch_CompanyId_ImportBatchId",
                        columns: x => new { x.CompanyId, x.ImportBatchId },
                        principalSchema: "dbo",
                        principalTable: "ImportBatch",
                        principalColumns: new[] { "CompanyId", "ImportBatchId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ImportRowIssue",
                schema: "dbo",
                columns: table => new
                {
                    ImportRowIssueId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    ImportRowId = table.Column<long>(type: "bigint", nullable: true),
                    Severity = table.Column<string>(type: "varchar(30)", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    FieldName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    OriginalValue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Message = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportRowIssue", x => x.ImportRowIssueId);
                    table.CheckConstraint("CK_ImportRowIssue_Severity", "Severity IN ('Error','Warning','Info')");
                    table.ForeignKey(
                        name: "FK_ImportRowIssue_ImportBatch_ImportBatchId",
                        column: x => x.ImportBatchId,
                        principalSchema: "dbo",
                        principalTable: "ImportBatch",
                        principalColumn: "ImportBatchId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Product",
                schema: "dbo",
                columns: table => new
                {
                    ProductId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    Sku = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Barcode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Category = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UnitOfMeasure = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    LeadTimeDays = table.Column<short>(type: "smallint", nullable: true),
                    PreferredSupplierName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedByImportBatchId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Product", x => x.ProductId);
                    table.UniqueConstraint("AK_Product_CompanyId_ProductId", x => new { x.CompanyId, x.ProductId });
                    table.CheckConstraint("CK_Product_LeadTimeDays", "LeadTimeDays IS NULL OR LeadTimeDays BETWEEN 0 AND 365");
                    table.ForeignKey(
                        name: "FK_Product_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "dbo",
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Product_ImportBatch_CreatedByImportBatchId",
                        column: x => x.CreatedByImportBatchId,
                        principalSchema: "dbo",
                        principalTable: "ImportBatch",
                        principalColumn: "ImportBatchId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecommendationInputBatch",
                schema: "dbo",
                columns: table => new
                {
                    RecommendationId = table.Column<long>(type: "bigint", nullable: false),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecommendationInputBatch", x => new { x.RecommendationId, x.ImportBatchId });
                    table.ForeignKey(
                        name: "FK_RecommendationInputBatch_ImportBatch_CompanyId_ImportBatchId",
                        columns: x => new { x.CompanyId, x.ImportBatchId },
                        principalSchema: "dbo",
                        principalTable: "ImportBatch",
                        principalColumns: new[] { "CompanyId", "ImportBatchId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecommendationInputBatch_Recommendation_CompanyId_RecommendationId",
                        columns: x => new { x.CompanyId, x.RecommendationId },
                        principalSchema: "dbo",
                        principalTable: "Recommendation",
                        principalColumns: new[] { "CompanyId", "RecommendationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecommendationItem",
                schema: "dbo",
                columns: table => new
                {
                    RecommendationItemId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    RecommendationId = table.Column<long>(type: "bigint", nullable: false),
                    WarehouseId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    FindingType = table.Column<string>(type: "varchar(30)", nullable: false),
                    StockSnapshotId = table.Column<long>(type: "bigint", nullable: false),
                    QuantityOnHand = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    QuantityOnOrder = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    SalesQtyInWindow = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    SalesRecordCount = table.Column<int>(type: "int", nullable: false),
                    AvgDailySales = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    LeadTimeDays = table.Column<short>(type: "smallint", nullable: true),
                    LeadTimeSource = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: true),
                    DaysOfCover = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: true),
                    ReorderPointQty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    SuggestedOrderQty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    ConfidenceLevel = table.Column<string>(type: "varchar(30)", nullable: true),
                    LimitationsText = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CalculationTraceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ExplanationText = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ExplanationSource = table.Column<string>(type: "varchar(30)", nullable: true),
                    ExplanationModel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ExplanationGeneratedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DecisionStatus = table.Column<string>(type: "varchar(30)", nullable: false),
                    ApprovedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    DecidedByUserId = table.Column<int>(type: "int", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DecisionNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecommendationItem", x => x.RecommendationItemId);
                    table.CheckConstraint("CK_RecommendationItem_ApprovedQuantity", "ApprovedQuantity IS NULL OR ApprovedQuantity >= 0");
                    table.CheckConstraint("CK_RecommendationItem_Confidence", "ConfidenceLevel IS NULL OR ConfidenceLevel IN ('High','Medium','Low')");
                    table.CheckConstraint("CK_RecommendationItem_Decision", "DecisionStatus IN ('Pending','Accepted','Modified','Rejected')");
                    table.CheckConstraint("CK_RecommendationItem_ExplanationSource", "ExplanationSource IS NULL OR ExplanationSource IN ('Template','AI')");
                    table.CheckConstraint("CK_RecommendationItem_FindingType", "FindingType IN ('StockoutRisk','Overstock','SlowMover','InsufficientData')");
                    table.CheckConstraint("CK_RecommendationItem_LeadTimeSource", "LeadTimeSource IS NULL OR LeadTimeSource IN ('Product','CompanyDefault')");
                    table.CheckConstraint("CK_RecommendationItem_SuggestedOrderQty", "SuggestedOrderQty IS NULL OR SuggestedOrderQty >= 0");
                    table.CheckConstraint("CK_RecommendationItem_Trace", "ISJSON(CalculationTraceJson) = 1");
                    table.ForeignKey(
                        name: "FK_RecommendationItem_Product_CompanyId_ProductId",
                        columns: x => new { x.CompanyId, x.ProductId },
                        principalSchema: "dbo",
                        principalTable: "Product",
                        principalColumns: new[] { "CompanyId", "ProductId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecommendationItem_Recommendation_CompanyId_RecommendationId",
                        columns: x => new { x.CompanyId, x.RecommendationId },
                        principalSchema: "dbo",
                        principalTable: "Recommendation",
                        principalColumns: new[] { "CompanyId", "RecommendationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecommendationItem_Warehouse_CompanyId_WarehouseId",
                        columns: x => new { x.CompanyId, x.WarehouseId },
                        principalSchema: "dbo",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "CompanyId", "WarehouseId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SalesRecord",
                schema: "dbo",
                columns: table => new
                {
                    SalesRecordId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    WarehouseId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    SaleDate = table.Column<DateTime>(type: "date", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    NetAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    DocumentNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    LineNumber = table.Column<int>(type: "int", nullable: true),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    ImportRowId = table.Column<long>(type: "bigint", nullable: false),
                    RecordStatus = table.Column<string>(type: "varchar(30)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesRecord", x => x.SalesRecordId);
                    table.CheckConstraint("CK_SalesRecord_LineNumber", "DocumentNumber IS NULL OR LineNumber IS NOT NULL");
                    table.CheckConstraint("CK_SalesRecord_Quantity", "Quantity <> 0");
                    table.CheckConstraint("CK_SalesRecord_RecordStatus", "RecordStatus IN ('Active','Superseded','Reverted')");
                    table.ForeignKey(
                        name: "FK_SalesRecord_ImportRow_ImportRowId",
                        column: x => x.ImportRowId,
                        principalSchema: "dbo",
                        principalTable: "ImportRow",
                        principalColumn: "ImportRowId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesRecord_Product_CompanyId_ProductId",
                        columns: x => new { x.CompanyId, x.ProductId },
                        principalSchema: "dbo",
                        principalTable: "Product",
                        principalColumns: new[] { "CompanyId", "ProductId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesRecord_Warehouse_CompanyId_WarehouseId",
                        columns: x => new { x.CompanyId, x.WarehouseId },
                        principalSchema: "dbo",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "CompanyId", "WarehouseId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockSnapshot",
                schema: "dbo",
                columns: table => new
                {
                    StockSnapshotId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: false),
                    WarehouseId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    AsOfDate = table.Column<DateTime>(type: "date", nullable: false),
                    QuantityOnHand = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    QuantityOnOrder = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    UnitCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    MinStockQty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    ImportRowId = table.Column<long>(type: "bigint", nullable: false),
                    RecordStatus = table.Column<string>(type: "varchar(30)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockSnapshot", x => x.StockSnapshotId);
                    table.UniqueConstraint("AK_StockSnapshot_CompanyId_StockSnapshotId", x => new { x.CompanyId, x.StockSnapshotId });
                    table.CheckConstraint("CK_StockSnapshot_MinStockQty", "MinStockQty IS NULL OR MinStockQty >= 0");
                    table.CheckConstraint("CK_StockSnapshot_OnOrder", "QuantityOnOrder IS NULL OR QuantityOnOrder >= 0");
                    table.CheckConstraint("CK_StockSnapshot_RecordStatus", "RecordStatus IN ('Active','Superseded','Reverted')");
                    table.CheckConstraint("CK_StockSnapshot_UnitCost", "UnitCost IS NULL OR UnitCost >= 0");
                    table.ForeignKey(
                        name: "FK_StockSnapshot_ImportRow_ImportRowId",
                        column: x => x.ImportRowId,
                        principalSchema: "dbo",
                        principalTable: "ImportRow",
                        principalColumn: "ImportRowId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockSnapshot_Product_CompanyId_ProductId",
                        columns: x => new { x.CompanyId, x.ProductId },
                        principalSchema: "dbo",
                        principalTable: "Product",
                        principalColumns: new[] { "CompanyId", "ProductId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockSnapshot_Warehouse_CompanyId_WarehouseId",
                        columns: x => new { x.CompanyId, x.WarehouseId },
                        principalSchema: "dbo",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "CompanyId", "WarehouseId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppUser_Email",
                schema: "dbo",
                table: "AppUser",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_ActorUserId_OccurredAt",
                schema: "dbo",
                table: "AuditLog",
                columns: new[] { "ActorUserId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_CompanyId_EntityType_EntityId_OccurredAt",
                schema: "dbo",
                table: "AuditLog",
                columns: new[] { "CompanyId", "EntityType", "EntityId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_CompanyId_OccurredAt",
                schema: "dbo",
                table: "AuditLog",
                columns: new[] { "CompanyId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyUser_UserId",
                schema: "dbo",
                table: "CompanyUser",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatch_CompanyId_ImportType_FileSha256",
                schema: "dbo",
                table: "ImportBatch",
                columns: new[] { "CompanyId", "ImportType", "FileSha256" },
                unique: true,
                filter: "[Status] IN ('Uploaded','Validated','Committed')");

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatch_CompanyId_ImportType_UploadedAt",
                schema: "dbo",
                table: "ImportBatch",
                columns: new[] { "CompanyId", "ImportType", "UploadedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatch_UploadedByUserId",
                schema: "dbo",
                table: "ImportBatch",
                column: "UploadedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportRow_CompanyId_ImportBatchId",
                schema: "dbo",
                table: "ImportRow",
                columns: new[] { "CompanyId", "ImportBatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportRow_ImportBatchId_RowNumber",
                schema: "dbo",
                table: "ImportRow",
                columns: new[] { "ImportBatchId", "RowNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportRow_ImportBatchId_Status",
                schema: "dbo",
                table: "ImportRow",
                columns: new[] { "ImportBatchId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportRowIssue_ImportBatchId_Severity_Code",
                schema: "dbo",
                table: "ImportRowIssue",
                columns: new[] { "ImportBatchId", "Severity", "Code" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportRowIssue_ImportRowId",
                schema: "dbo",
                table: "ImportRowIssue",
                column: "ImportRowId");

            migrationBuilder.CreateIndex(
                name: "IX_Product_CompanyId_Barcode",
                schema: "dbo",
                table: "Product",
                columns: new[] { "CompanyId", "Barcode" },
                filter: "[Barcode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Product_CompanyId_Sku",
                schema: "dbo",
                table: "Product",
                columns: new[] { "CompanyId", "Sku" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Product_CreatedByImportBatchId",
                schema: "dbo",
                table: "Product",
                column: "CreatedByImportBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_Recommendation_CompanyId_GeneratedAt",
                schema: "dbo",
                table: "Recommendation",
                columns: new[] { "CompanyId", "GeneratedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Recommendation_SupersededByRecommendationId",
                schema: "dbo",
                table: "Recommendation",
                column: "SupersededByRecommendationId");

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationInputBatch_CompanyId_ImportBatchId",
                schema: "dbo",
                table: "RecommendationInputBatch",
                columns: new[] { "CompanyId", "ImportBatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationInputBatch_CompanyId_RecommendationId",
                schema: "dbo",
                table: "RecommendationInputBatch",
                columns: new[] { "CompanyId", "RecommendationId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_CompanyId_ProductId",
                schema: "dbo",
                table: "RecommendationItem",
                columns: new[] { "CompanyId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_CompanyId_RecommendationId",
                schema: "dbo",
                table: "RecommendationItem",
                columns: new[] { "CompanyId", "RecommendationId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_CompanyId_WarehouseId",
                schema: "dbo",
                table: "RecommendationItem",
                columns: new[] { "CompanyId", "WarehouseId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_RecommendationId_FindingType_DecisionStatus",
                schema: "dbo",
                table: "RecommendationItem",
                columns: new[] { "RecommendationId", "FindingType", "DecisionStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_RecommendationId_WarehouseId_ProductId",
                schema: "dbo",
                table: "RecommendationItem",
                columns: new[] { "RecommendationId", "WarehouseId", "ProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesRecord_CompanyId_ProductId_WarehouseId_SaleDate",
                schema: "dbo",
                table: "SalesRecord",
                columns: new[] { "CompanyId", "ProductId", "WarehouseId", "SaleDate" },
                filter: "[RecordStatus] = 'Active'")
                .Annotation("SqlServer:Include", new[] { "Quantity", "NetAmount" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesRecord_CompanyId_WarehouseId_DocumentNumber_LineNumber",
                schema: "dbo",
                table: "SalesRecord",
                columns: new[] { "CompanyId", "WarehouseId", "DocumentNumber", "LineNumber" },
                unique: true,
                filter: "[RecordStatus] = 'Active' AND [DocumentNumber] IS NOT NULL AND [LineNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SalesRecord_ImportBatchId",
                schema: "dbo",
                table: "SalesRecord",
                column: "ImportBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesRecord_ImportRowId",
                schema: "dbo",
                table: "SalesRecord",
                column: "ImportRowId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockSnapshot_CompanyId_ProductId_WarehouseId_AsOfDate",
                schema: "dbo",
                table: "StockSnapshot",
                columns: new[] { "CompanyId", "ProductId", "WarehouseId", "AsOfDate" },
                filter: "[RecordStatus] = 'Active'")
                .Annotation("SqlServer:Include", new[] { "QuantityOnHand", "QuantityOnOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_StockSnapshot_CompanyId_WarehouseId_ProductId_AsOfDate",
                schema: "dbo",
                table: "StockSnapshot",
                columns: new[] { "CompanyId", "WarehouseId", "ProductId", "AsOfDate" },
                unique: true,
                filter: "[RecordStatus] = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_StockSnapshot_ImportBatchId",
                schema: "dbo",
                table: "StockSnapshot",
                column: "ImportBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockSnapshot_ImportRowId",
                schema: "dbo",
                table: "StockSnapshot",
                column: "ImportRowId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Warehouse_CompanyId_Code",
                schema: "dbo",
                table: "Warehouse",
                columns: new[] { "CompanyId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditLog",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CompanyUser",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ImportRowIssue",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "RecommendationInputBatch",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "RecommendationItem",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SalesRecord",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "StockSnapshot",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Recommendation",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ImportRow",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Product",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Warehouse",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ImportBatch",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AppUser",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Company",
                schema: "dbo");
        }
    }
}
