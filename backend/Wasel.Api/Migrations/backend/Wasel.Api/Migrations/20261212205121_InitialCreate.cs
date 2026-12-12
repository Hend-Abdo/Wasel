using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Wasel.Api.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppUser",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    FailedLoginCount = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)0),
                    LockoutEndAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LastLoginAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppUser", x => x.UserId);
                });

            migrationBuilder.CreateTable(
                name: "AuditLog",
                columns: table => new
                {
                    AuditLogId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: true),
                    ActorType = table.Column<string>(type: "varchar(30)", nullable: false),
                    ActorUserId = table.Column<int>(type: "integer", nullable: true),
                    EventType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    EntityType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    EntityId = table.Column<long>(type: "bigint", nullable: true),
                    OccurredAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uuid", nullable: true),
                    DetailsJson = table.Column<string>(type: "text", nullable: true),
                    IpAddress = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLog", x => x.AuditLogId);
                    table.CheckConstraint("CK_AuditLog_ActorType", "\"ActorType\" IN ('User','System','AI')");
                    table.CheckConstraint("CK_AuditLog_Details", "\"DetailsJson\" IS NULL OR pg_input_is_valid(\"DetailsJson\", 'json')");
                });

            migrationBuilder.CreateTable(
                name: "Company",
                columns: table => new
                {
                    CompanyId = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CurrencyCode = table.Column<string>(type: "char(3)", nullable: false, defaultValue: "EGP"),
                    TimeZoneId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValue: "Africa/Cairo"),
                    DefaultLeadTimeDays = table.Column<short>(type: "smallint", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Company", x => x.CompanyId);
                    table.CheckConstraint("CK_Company_CurrencyCode", "\"CurrencyCode\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_Company_DefaultLeadTimeDays", "\"DefaultLeadTimeDays\" IS NULL OR \"DefaultLeadTimeDays\" BETWEEN 0 AND 365");
                });

            migrationBuilder.CreateTable(
                name: "CompanyUser",
                columns: table => new
                {
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Role = table.Column<string>(type: "varchar(30)", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyUser", x => new { x.CompanyId, x.UserId });
                    table.ForeignKey(
                        name: "FK_CompanyUser_AppUser_UserId",
                        column: x => x.UserId,
                        principalTable: "AppUser",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyUser_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ImportBatch",
                columns: table => new
                {
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    ImportType = table.Column<string>(type: "varchar(30)", nullable: false),
                    SourceFormat = table.Column<string>(type: "varchar(30)", nullable: false),
                    FileName = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    FileSha256 = table.Column<byte[]>(type: "bytea", nullable: false),
                    Status = table.Column<string>(type: "varchar(30)", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    PeriodEnd = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    TotalRows = table.Column<int>(type: "integer", nullable: false),
                    ValidRows = table.Column<int>(type: "integer", nullable: false),
                    WarningRows = table.Column<int>(type: "integer", nullable: false),
                    ErrorRows = table.Column<int>(type: "integer", nullable: false),
                    UploadedByUserId = table.Column<int>(type: "integer", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CommittedByUserId = table.Column<int>(type: "integer", nullable: true),
                    CommittedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RevertedByUserId = table.Column<int>(type: "integer", nullable: true),
                    RevertedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RevertReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ReplacesImportBatchId = table.Column<long>(type: "bigint", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportBatch", x => x.ImportBatchId);
                    table.UniqueConstraint("AK_ImportBatch_CompanyId_ImportBatchId", x => new { x.CompanyId, x.ImportBatchId });
                    table.CheckConstraint("CK_ImportBatch_CommitColumns", "(\"CommittedByUserId\" IS NULL AND \"CommittedAt\" IS NULL) OR (\"CommittedByUserId\" IS NOT NULL AND \"CommittedAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_ImportBatch_ImportType", "\"ImportType\" IN ('Stock','Sales')");
                    table.CheckConstraint("CK_ImportBatch_Period", "\"PeriodStart\" IS NULL OR \"PeriodEnd\" IS NULL OR \"PeriodStart\" <= \"PeriodEnd\"");
                    table.CheckConstraint("CK_ImportBatch_SourceFormat", "\"SourceFormat\" IN ('CSV','XLSX')");
                    table.CheckConstraint("CK_ImportBatch_Status", "\"Status\" IN ('Uploaded','Validated','Committed','Discarded','Failed','Superseded','Reverted')");
                    table.ForeignKey(
                        name: "FK_ImportBatch_AppUser_UploadedByUserId",
                        column: x => x.UploadedByUserId,
                        principalTable: "AppUser",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ImportBatch_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Recommendation",
                columns: table => new
                {
                    RecommendationId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "varchar(30)", nullable: false),
                    StockAsOfDate = table.Column<DateTime>(type: "date", nullable: false),
                    SalesWindowStart = table.Column<DateTime>(type: "date", nullable: false),
                    SalesWindowEnd = table.Column<DateTime>(type: "date", nullable: false),
                    CalculationVersion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ParametersJson = table.Column<string>(type: "text", nullable: false),
                    ProductsAnalyzed = table.Column<int>(type: "integer", nullable: false),
                    ItemsFlagged = table.Column<int>(type: "integer", nullable: false),
                    GeneratedByUserId = table.Column<int>(type: "integer", nullable: true),
                    GeneratedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DecidedByUserId = table.Column<int>(type: "integer", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DecisionNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SupersededByRecommendationId = table.Column<long>(type: "bigint", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recommendation", x => x.RecommendationId);
                    table.UniqueConstraint("AK_Recommendation_CompanyId_RecommendationId", x => new { x.CompanyId, x.RecommendationId });
                    table.CheckConstraint("CK_Recommendation_Decided", "(\"Status\" NOT IN ('Approved','Rejected')) OR (\"DecidedByUserId\" IS NOT NULL AND \"DecidedAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_Recommendation_Status", "\"Status\" IN ('Draft','Approved','Rejected','Superseded')");
                    table.CheckConstraint("CK_Recommendation_Window", "\"SalesWindowStart\" <= \"SalesWindowEnd\"");
                    table.ForeignKey(
                        name: "FK_Recommendation_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Recommendation_Recommendation_SupersededByRecommendationId",
                        column: x => x.SupersededByRecommendationId,
                        principalTable: "Recommendation",
                        principalColumn: "RecommendationId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Warehouse",
                columns: table => new
                {
                    WarehouseId = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Warehouse", x => x.WarehouseId);
                    table.UniqueConstraint("AK_Warehouse_CompanyId_WarehouseId", x => new { x.CompanyId, x.WarehouseId });
                    table.ForeignKey(
                        name: "FK_Warehouse_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ImportRow",
                columns: table => new
                {
                    ImportRowId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    RowNumber = table.Column<int>(type: "integer", nullable: false),
                    RawData = table.Column<string>(type: "text", nullable: false),
                    ParsedData = table.Column<string>(type: "text", nullable: true),
                    RowHash = table.Column<byte[]>(type: "bytea", nullable: true),
                    Status = table.Column<string>(type: "varchar(30)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportRow", x => x.ImportRowId);
                    table.UniqueConstraint("AK_ImportRow_CompanyId_ImportRowId", x => new { x.CompanyId, x.ImportRowId });
                    table.CheckConstraint("CK_ImportRow_ParsedData", "\"ParsedData\" IS NULL OR pg_input_is_valid(\"ParsedData\", 'json')");
                    table.CheckConstraint("CK_ImportRow_RawData", "pg_input_is_valid(\"RawData\", 'json')");
                    table.CheckConstraint("CK_ImportRow_Status", "\"Status\" IN ('Pending','Valid','Warning','Error')");
                    table.ForeignKey(
                        name: "FK_ImportRow_ImportBatch_CompanyId_ImportBatchId",
                        columns: x => new { x.CompanyId, x.ImportBatchId },
                        principalTable: "ImportBatch",
                        principalColumns: new[] { "CompanyId", "ImportBatchId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ImportRowIssue",
                columns: table => new
                {
                    ImportRowIssueId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    ImportRowId = table.Column<long>(type: "bigint", nullable: true),
                    Severity = table.Column<string>(type: "varchar(30)", nullable: false),
                    Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    FieldName = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    OriginalValue = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportRowIssue", x => x.ImportRowIssueId);
                    table.CheckConstraint("CK_ImportRowIssue_Severity", "\"Severity\" IN ('Error','Warning','Info')");
                    table.ForeignKey(
                        name: "FK_ImportRowIssue_ImportBatch_ImportBatchId",
                        column: x => x.ImportBatchId,
                        principalTable: "ImportBatch",
                        principalColumn: "ImportBatchId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Product",
                columns: table => new
                {
                    ProductId = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    Sku = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Barcode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UnitOfMeasure = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    LeadTimeDays = table.Column<short>(type: "smallint", nullable: true),
                    PreferredSupplierName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedByImportBatchId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Product", x => x.ProductId);
                    table.UniqueConstraint("AK_Product_CompanyId_ProductId", x => new { x.CompanyId, x.ProductId });
                    table.CheckConstraint("CK_Product_LeadTimeDays", "\"LeadTimeDays\" IS NULL OR \"LeadTimeDays\" BETWEEN 0 AND 365");
                    table.ForeignKey(
                        name: "FK_Product_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Company",
                        principalColumn: "CompanyId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Product_ImportBatch_CreatedByImportBatchId",
                        column: x => x.CreatedByImportBatchId,
                        principalTable: "ImportBatch",
                        principalColumn: "ImportBatchId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecommendationInputBatch",
                columns: table => new
                {
                    RecommendationId = table.Column<long>(type: "bigint", nullable: false),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    CompanyId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecommendationInputBatch", x => new { x.RecommendationId, x.ImportBatchId });
                    table.ForeignKey(
                        name: "FK_RecommendationInputBatch_ImportBatch_CompanyId_ImportBatchId",
                        columns: x => new { x.CompanyId, x.ImportBatchId },
                        principalTable: "ImportBatch",
                        principalColumns: new[] { "CompanyId", "ImportBatchId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecommendationInputBatch_Recommendation_CompanyId_Recommend~",
                        columns: x => new { x.CompanyId, x.RecommendationId },
                        principalTable: "Recommendation",
                        principalColumns: new[] { "CompanyId", "RecommendationId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecommendationItem",
                columns: table => new
                {
                    RecommendationItemId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    RecommendationId = table.Column<long>(type: "bigint", nullable: false),
                    WarehouseId = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    FindingType = table.Column<string>(type: "varchar(30)", nullable: false),
                    StockSnapshotId = table.Column<long>(type: "bigint", nullable: false),
                    QuantityOnHand = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    QuantityOnOrder = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    SalesQtyInWindow = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    SalesRecordCount = table.Column<int>(type: "integer", nullable: false),
                    AvgDailySales = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    LeadTimeDays = table.Column<short>(type: "smallint", nullable: true),
                    LeadTimeSource = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    DaysOfCover = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    ReorderPointQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    SuggestedOrderQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    ConfidenceLevel = table.Column<string>(type: "varchar(30)", nullable: true),
                    LimitationsText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CalculationTraceJson = table.Column<string>(type: "text", nullable: false),
                    ExplanationText = table.Column<string>(type: "text", nullable: true),
                    ExplanationSource = table.Column<string>(type: "varchar(30)", nullable: true),
                    ExplanationModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ExplanationGeneratedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DecisionStatus = table.Column<string>(type: "varchar(30)", nullable: false),
                    ApprovedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    DecidedByUserId = table.Column<int>(type: "integer", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DecisionNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecommendationItem", x => x.RecommendationItemId);
                    table.CheckConstraint("CK_RecommendationItem_ApprovedQuantity", "\"ApprovedQuantity\" IS NULL OR \"ApprovedQuantity\" >= 0");
                    table.CheckConstraint("CK_RecommendationItem_Confidence", "\"ConfidenceLevel\" IS NULL OR \"ConfidenceLevel\" IN ('High','Medium','Low')");
                    table.CheckConstraint("CK_RecommendationItem_Decision", "\"DecisionStatus\" IN ('Pending','Accepted','Modified','Rejected')");
                    table.CheckConstraint("CK_RecommendationItem_ExplanationSource", "\"ExplanationSource\" IS NULL OR \"ExplanationSource\" IN ('Template','AI')");
                    table.CheckConstraint("CK_RecommendationItem_FindingType", "\"FindingType\" IN ('StockoutRisk','Overstock','SlowMover','InsufficientData')");
                    table.CheckConstraint("CK_RecommendationItem_LeadTimeSource", "\"LeadTimeSource\" IS NULL OR \"LeadTimeSource\" IN ('Product','CompanyDefault')");
                    table.CheckConstraint("CK_RecommendationItem_SuggestedOrderQty", "\"SuggestedOrderQty\" IS NULL OR \"SuggestedOrderQty\" >= 0");
                    table.ForeignKey(
                        name: "FK_RecommendationItem_Product_CompanyId_ProductId",
                        columns: x => new { x.CompanyId, x.ProductId },
                        principalTable: "Product",
                        principalColumns: new[] { "CompanyId", "ProductId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecommendationItem_Recommendation_CompanyId_RecommendationId",
                        columns: x => new { x.CompanyId, x.RecommendationId },
                        principalTable: "Recommendation",
                        principalColumns: new[] { "CompanyId", "RecommendationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecommendationItem_Warehouse_CompanyId_WarehouseId",
                        columns: x => new { x.CompanyId, x.WarehouseId },
                        principalTable: "Warehouse",
                        principalColumns: new[] { "CompanyId", "WarehouseId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SalesRecord",
                columns: table => new
                {
                    SalesRecordId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    WarehouseId = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    SaleDate = table.Column<DateTime>(type: "date", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    NetAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    DocumentNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    LineNumber = table.Column<int>(type: "integer", nullable: true),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    ImportRowId = table.Column<long>(type: "bigint", nullable: false),
                    RecordStatus = table.Column<string>(type: "varchar(30)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesRecord", x => x.SalesRecordId);
                    table.CheckConstraint("CK_SalesRecord_LineNumber", "\"DocumentNumber\" IS NULL OR \"LineNumber\" IS NOT NULL");
                    table.CheckConstraint("CK_SalesRecord_Quantity", "\"Quantity\" <> 0");
                    table.CheckConstraint("CK_SalesRecord_RecordStatus", "\"RecordStatus\" IN ('Active','Superseded','Reverted')");
                    table.ForeignKey(
                        name: "FK_SalesRecord_ImportRow_ImportRowId",
                        column: x => x.ImportRowId,
                        principalTable: "ImportRow",
                        principalColumn: "ImportRowId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesRecord_Product_CompanyId_ProductId",
                        columns: x => new { x.CompanyId, x.ProductId },
                        principalTable: "Product",
                        principalColumns: new[] { "CompanyId", "ProductId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesRecord_Warehouse_CompanyId_WarehouseId",
                        columns: x => new { x.CompanyId, x.WarehouseId },
                        principalTable: "Warehouse",
                        principalColumns: new[] { "CompanyId", "WarehouseId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockSnapshot",
                columns: table => new
                {
                    StockSnapshotId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    WarehouseId = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    AsOfDate = table.Column<DateTime>(type: "date", nullable: false),
                    QuantityOnHand = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    QuantityOnOrder = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    UnitCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    MinStockQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    ImportBatchId = table.Column<long>(type: "bigint", nullable: false),
                    ImportRowId = table.Column<long>(type: "bigint", nullable: false),
                    RecordStatus = table.Column<string>(type: "varchar(30)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockSnapshot", x => x.StockSnapshotId);
                    table.UniqueConstraint("AK_StockSnapshot_CompanyId_StockSnapshotId", x => new { x.CompanyId, x.StockSnapshotId });
                    table.CheckConstraint("CK_StockSnapshot_MinStockQty", "\"MinStockQty\" IS NULL OR \"MinStockQty\" >= 0");
                    table.CheckConstraint("CK_StockSnapshot_OnOrder", "\"QuantityOnOrder\" IS NULL OR \"QuantityOnOrder\" >= 0");
                    table.CheckConstraint("CK_StockSnapshot_RecordStatus", "\"RecordStatus\" IN ('Active','Superseded','Reverted')");
                    table.CheckConstraint("CK_StockSnapshot_UnitCost", "\"UnitCost\" IS NULL OR \"UnitCost\" >= 0");
                    table.ForeignKey(
                        name: "FK_StockSnapshot_ImportRow_ImportRowId",
                        column: x => x.ImportRowId,
                        principalTable: "ImportRow",
                        principalColumn: "ImportRowId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockSnapshot_Product_CompanyId_ProductId",
                        columns: x => new { x.CompanyId, x.ProductId },
                        principalTable: "Product",
                        principalColumns: new[] { "CompanyId", "ProductId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockSnapshot_Warehouse_CompanyId_WarehouseId",
                        columns: x => new { x.CompanyId, x.WarehouseId },
                        principalTable: "Warehouse",
                        principalColumns: new[] { "CompanyId", "WarehouseId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppUser_Email",
                table: "AppUser",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_ActorUserId_OccurredAt",
                table: "AuditLog",
                columns: new[] { "ActorUserId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_CompanyId_EntityType_EntityId_OccurredAt",
                table: "AuditLog",
                columns: new[] { "CompanyId", "EntityType", "EntityId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_CompanyId_OccurredAt",
                table: "AuditLog",
                columns: new[] { "CompanyId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyUser_UserId",
                table: "CompanyUser",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatch_CompanyId_ImportType_FileSha256",
                table: "ImportBatch",
                columns: new[] { "CompanyId", "ImportType", "FileSha256" },
                unique: true,
                filter: "\"Status\" IN ('Uploaded','Validated','Committed')");

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatch_CompanyId_ImportType_UploadedAt",
                table: "ImportBatch",
                columns: new[] { "CompanyId", "ImportType", "UploadedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatch_UploadedByUserId",
                table: "ImportBatch",
                column: "UploadedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportRow_CompanyId_ImportBatchId",
                table: "ImportRow",
                columns: new[] { "CompanyId", "ImportBatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportRow_ImportBatchId_RowNumber",
                table: "ImportRow",
                columns: new[] { "ImportBatchId", "RowNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportRow_ImportBatchId_Status",
                table: "ImportRow",
                columns: new[] { "ImportBatchId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportRowIssue_ImportBatchId_Severity_Code",
                table: "ImportRowIssue",
                columns: new[] { "ImportBatchId", "Severity", "Code" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportRowIssue_ImportRowId",
                table: "ImportRowIssue",
                column: "ImportRowId");

            migrationBuilder.CreateIndex(
                name: "IX_Product_CompanyId_Barcode",
                table: "Product",
                columns: new[] { "CompanyId", "Barcode" },
                filter: "\"Barcode\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Product_CompanyId_Sku",
                table: "Product",
                columns: new[] { "CompanyId", "Sku" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Product_CreatedByImportBatchId",
                table: "Product",
                column: "CreatedByImportBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_Recommendation_CompanyId_GeneratedAt",
                table: "Recommendation",
                columns: new[] { "CompanyId", "GeneratedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Recommendation_SupersededByRecommendationId",
                table: "Recommendation",
                column: "SupersededByRecommendationId");

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationInputBatch_CompanyId_ImportBatchId",
                table: "RecommendationInputBatch",
                columns: new[] { "CompanyId", "ImportBatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationInputBatch_CompanyId_RecommendationId",
                table: "RecommendationInputBatch",
                columns: new[] { "CompanyId", "RecommendationId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_CompanyId_ProductId",
                table: "RecommendationItem",
                columns: new[] { "CompanyId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_CompanyId_RecommendationId",
                table: "RecommendationItem",
                columns: new[] { "CompanyId", "RecommendationId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_CompanyId_WarehouseId",
                table: "RecommendationItem",
                columns: new[] { "CompanyId", "WarehouseId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_RecommendationId_FindingType_DecisionSta~",
                table: "RecommendationItem",
                columns: new[] { "RecommendationId", "FindingType", "DecisionStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_RecommendationItem_RecommendationId_WarehouseId_ProductId",
                table: "RecommendationItem",
                columns: new[] { "RecommendationId", "WarehouseId", "ProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesRecord_CompanyId_ProductId_WarehouseId_SaleDate",
                table: "SalesRecord",
                columns: new[] { "CompanyId", "ProductId", "WarehouseId", "SaleDate" },
                filter: "\"RecordStatus\" = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_SalesRecord_CompanyId_WarehouseId_DocumentNumber_LineNumber",
                table: "SalesRecord",
                columns: new[] { "CompanyId", "WarehouseId", "DocumentNumber", "LineNumber" },
                unique: true,
                filter: "\"RecordStatus\" = 'Active' AND \"DocumentNumber\" IS NOT NULL AND \"LineNumber\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SalesRecord_ImportBatchId",
                table: "SalesRecord",
                column: "ImportBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesRecord_ImportRowId",
                table: "SalesRecord",
                column: "ImportRowId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockSnapshot_CompanyId_ProductId_WarehouseId_AsOfDate",
                table: "StockSnapshot",
                columns: new[] { "CompanyId", "ProductId", "WarehouseId", "AsOfDate" },
                filter: "\"RecordStatus\" = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_StockSnapshot_CompanyId_WarehouseId_ProductId_AsOfDate",
                table: "StockSnapshot",
                columns: new[] { "CompanyId", "WarehouseId", "ProductId", "AsOfDate" },
                unique: true,
                filter: "\"RecordStatus\" = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_StockSnapshot_ImportBatchId",
                table: "StockSnapshot",
                column: "ImportBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockSnapshot_ImportRowId",
                table: "StockSnapshot",
                column: "ImportRowId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Warehouse_CompanyId_Code",
                table: "Warehouse",
                columns: new[] { "CompanyId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditLog");

            migrationBuilder.DropTable(
                name: "CompanyUser");

            migrationBuilder.DropTable(
                name: "ImportRowIssue");

            migrationBuilder.DropTable(
                name: "RecommendationInputBatch");

            migrationBuilder.DropTable(
                name: "RecommendationItem");

            migrationBuilder.DropTable(
                name: "SalesRecord");

            migrationBuilder.DropTable(
                name: "StockSnapshot");

            migrationBuilder.DropTable(
                name: "Recommendation");

            migrationBuilder.DropTable(
                name: "ImportRow");

            migrationBuilder.DropTable(
                name: "Product");

            migrationBuilder.DropTable(
                name: "Warehouse");

            migrationBuilder.DropTable(
                name: "ImportBatch");

            migrationBuilder.DropTable(
                name: "AppUser");

            migrationBuilder.DropTable(
                name: "Company");
        }
    }
}
