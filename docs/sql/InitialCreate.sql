IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [dbo].[AppUser] (
    [UserId] int NOT NULL IDENTITY,
    [Email] nvarchar(256) NOT NULL,
    [DisplayName] nvarchar(150) NOT NULL,
    [PasswordHash] nvarchar(512) NULL,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [FailedLoginCount] smallint NOT NULL DEFAULT CAST(0 AS smallint),
    [LockoutEndAt] datetime2 NULL,
    [LastLoginAt] datetime2 NULL,
    [CreatedAt] datetime2 NOT NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_AppUser] PRIMARY KEY ([UserId])
);
GO

CREATE TABLE [dbo].[AuditLog] (
    [AuditLogId] bigint NOT NULL IDENTITY,
    [CompanyId] int NULL,
    [ActorType] varchar(30) NOT NULL,
    [ActorUserId] int NULL,
    [EventType] nvarchar(60) NOT NULL,
    [EntityType] nvarchar(40) NULL,
    [EntityId] bigint NULL,
    [OccurredAt] datetime2 NOT NULL,
    [CorrelationId] uniqueidentifier NULL,
    [DetailsJson] nvarchar(max) NULL,
    [IpAddress] nvarchar(45) NULL,
    CONSTRAINT [PK_AuditLog] PRIMARY KEY ([AuditLogId]),
    CONSTRAINT [CK_AuditLog_ActorType] CHECK (ActorType IN ('User','System','AI')),
    CONSTRAINT [CK_AuditLog_Details] CHECK (DetailsJson IS NULL OR ISJSON(DetailsJson) = 1)
);
GO

CREATE TABLE [dbo].[Company] (
    [CompanyId] int NOT NULL IDENTITY,
    [Name] nvarchar(200) NOT NULL,
    [CurrencyCode] char(3) NOT NULL DEFAULT 'EGP',
    [TimeZoneId] nvarchar(64) NOT NULL DEFAULT N'Africa/Cairo',
    [DefaultLeadTimeDays] smallint NULL,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedAt] datetime2 NOT NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_Company] PRIMARY KEY ([CompanyId]),
    CONSTRAINT [CK_Company_CurrencyCode] CHECK (CurrencyCode NOT LIKE '%[^A-Z]%' AND LEN(CurrencyCode) = 3),
    CONSTRAINT [CK_Company_DefaultLeadTimeDays] CHECK (DefaultLeadTimeDays IS NULL OR DefaultLeadTimeDays BETWEEN 0 AND 365)
);
GO

CREATE TABLE [dbo].[CompanyUser] (
    [CompanyId] int NOT NULL,
    [UserId] int NOT NULL,
    [Role] varchar(30) NOT NULL,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_CompanyUser] PRIMARY KEY ([CompanyId], [UserId]),
    CONSTRAINT [FK_CompanyUser_AppUser_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[AppUser] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompanyUser_Company_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [dbo].[Company] ([CompanyId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[ImportBatch] (
    [ImportBatchId] bigint NOT NULL IDENTITY,
    [CompanyId] int NOT NULL,
    [ImportType] varchar(30) NOT NULL,
    [SourceFormat] varchar(30) NOT NULL,
    [FileName] nvarchar(260) NOT NULL,
    [FileSizeBytes] bigint NOT NULL,
    [FileSha256] binary(32) NOT NULL,
    [Status] varchar(30) NOT NULL,
    [PeriodStart] datetime2 NULL,
    [PeriodEnd] datetime2 NULL,
    [TotalRows] int NOT NULL,
    [ValidRows] int NOT NULL,
    [WarningRows] int NOT NULL,
    [ErrorRows] int NOT NULL,
    [UploadedByUserId] int NOT NULL,
    [UploadedAt] datetime2 NOT NULL,
    [CommittedByUserId] int NULL,
    [CommittedAt] datetime2 NULL,
    [RevertedByUserId] int NULL,
    [RevertedAt] datetime2 NULL,
    [RevertReason] nvarchar(500) NULL,
    [ReplacesImportBatchId] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_ImportBatch] PRIMARY KEY ([ImportBatchId]),
    CONSTRAINT [AK_ImportBatch_CompanyId_ImportBatchId] UNIQUE ([CompanyId], [ImportBatchId]),
    CONSTRAINT [CK_ImportBatch_CommitColumns] CHECK ((CommittedByUserId IS NULL AND CommittedAt IS NULL) OR (CommittedByUserId IS NOT NULL AND CommittedAt IS NOT NULL)),
    CONSTRAINT [CK_ImportBatch_ImportType] CHECK (ImportType IN ('Stock','Sales')),
    CONSTRAINT [CK_ImportBatch_Period] CHECK (PeriodStart IS NULL OR PeriodEnd IS NULL OR PeriodStart <= PeriodEnd),
    CONSTRAINT [CK_ImportBatch_SourceFormat] CHECK (SourceFormat IN ('CSV','XLSX')),
    CONSTRAINT [CK_ImportBatch_Status] CHECK (Status IN ('Uploaded','Validated','Committed','Discarded','Failed','Superseded','Reverted')),
    CONSTRAINT [FK_ImportBatch_AppUser_UploadedByUserId] FOREIGN KEY ([UploadedByUserId]) REFERENCES [dbo].[AppUser] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_ImportBatch_Company_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [dbo].[Company] ([CompanyId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[Recommendation] (
    [RecommendationId] bigint NOT NULL IDENTITY,
    [CompanyId] int NOT NULL,
    [Status] varchar(30) NOT NULL,
    [StockAsOfDate] date NOT NULL,
    [SalesWindowStart] date NOT NULL,
    [SalesWindowEnd] date NOT NULL,
    [CalculationVersion] nvarchar(20) NOT NULL,
    [ParametersJson] nvarchar(max) NOT NULL,
    [ProductsAnalyzed] int NOT NULL,
    [ItemsFlagged] int NOT NULL,
    [GeneratedByUserId] int NULL,
    [GeneratedAt] datetime2 NOT NULL,
    [DecidedByUserId] int NULL,
    [DecidedAt] datetime2 NULL,
    [DecisionNote] nvarchar(500) NULL,
    [SupersededByRecommendationId] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_Recommendation] PRIMARY KEY ([RecommendationId]),
    CONSTRAINT [AK_Recommendation_CompanyId_RecommendationId] UNIQUE ([CompanyId], [RecommendationId]),
    CONSTRAINT [CK_Recommendation_Decided] CHECK ((Status NOT IN ('Approved','Rejected')) OR (DecidedByUserId IS NOT NULL AND DecidedAt IS NOT NULL)),
    CONSTRAINT [CK_Recommendation_Parameters] CHECK (ISJSON(ParametersJson) = 1),
    CONSTRAINT [CK_Recommendation_Status] CHECK (Status IN ('Draft','Approved','Rejected','Superseded')),
    CONSTRAINT [CK_Recommendation_Window] CHECK (SalesWindowStart <= SalesWindowEnd),
    CONSTRAINT [FK_Recommendation_Company_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [dbo].[Company] ([CompanyId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Recommendation_Recommendation_SupersededByRecommendationId] FOREIGN KEY ([SupersededByRecommendationId]) REFERENCES [dbo].[Recommendation] ([RecommendationId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[Warehouse] (
    [WarehouseId] int NOT NULL IDENTITY,
    [CompanyId] int NOT NULL,
    [Code] nvarchar(30) NOT NULL,
    [Name] nvarchar(150) NOT NULL,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedAt] datetime2 NOT NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_Warehouse] PRIMARY KEY ([WarehouseId]),
    CONSTRAINT [AK_Warehouse_CompanyId_WarehouseId] UNIQUE ([CompanyId], [WarehouseId]),
    CONSTRAINT [FK_Warehouse_Company_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [dbo].[Company] ([CompanyId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[ImportRow] (
    [ImportRowId] bigint NOT NULL IDENTITY,
    [CompanyId] int NOT NULL,
    [ImportBatchId] bigint NOT NULL,
    [RowNumber] int NOT NULL,
    [RawData] nvarchar(max) NOT NULL,
    [ParsedData] nvarchar(max) NULL,
    [RowHash] binary(32) NULL,
    [Status] varchar(30) NOT NULL,
    CONSTRAINT [PK_ImportRow] PRIMARY KEY ([ImportRowId]),
    CONSTRAINT [AK_ImportRow_CompanyId_ImportRowId] UNIQUE ([CompanyId], [ImportRowId]),
    CONSTRAINT [CK_ImportRow_ParsedData] CHECK (ParsedData IS NULL OR ISJSON(ParsedData) = 1),
    CONSTRAINT [CK_ImportRow_RawData] CHECK (ISJSON(RawData) = 1),
    CONSTRAINT [CK_ImportRow_Status] CHECK (Status IN ('Pending','Valid','Warning','Error')),
    CONSTRAINT [FK_ImportRow_ImportBatch_CompanyId_ImportBatchId] FOREIGN KEY ([CompanyId], [ImportBatchId]) REFERENCES [dbo].[ImportBatch] ([CompanyId], [ImportBatchId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[ImportRowIssue] (
    [ImportRowIssueId] bigint NOT NULL IDENTITY,
    [CompanyId] int NOT NULL,
    [ImportBatchId] bigint NOT NULL,
    [ImportRowId] bigint NULL,
    [Severity] varchar(30) NOT NULL,
    [Code] nvarchar(50) NOT NULL,
    [FieldName] nvarchar(60) NULL,
    [OriginalValue] nvarchar(200) NULL,
    [Message] nvarchar(500) NOT NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_ImportRowIssue] PRIMARY KEY ([ImportRowIssueId]),
    CONSTRAINT [CK_ImportRowIssue_Severity] CHECK (Severity IN ('Error','Warning','Info')),
    CONSTRAINT [FK_ImportRowIssue_ImportBatch_ImportBatchId] FOREIGN KEY ([ImportBatchId]) REFERENCES [dbo].[ImportBatch] ([ImportBatchId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[Product] (
    [ProductId] int NOT NULL IDENTITY,
    [CompanyId] int NOT NULL,
    [Sku] nvarchar(50) NOT NULL,
    [Name] nvarchar(200) NOT NULL,
    [Barcode] nvarchar(50) NULL,
    [Category] nvarchar(100) NULL,
    [UnitOfMeasure] nvarchar(30) NOT NULL,
    [LeadTimeDays] smallint NULL,
    [PreferredSupplierName] nvarchar(200) NULL,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedByImportBatchId] bigint NULL,
    [CreatedAt] datetime2 NOT NULL,
    [UpdatedAt] datetime2 NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_Product] PRIMARY KEY ([ProductId]),
    CONSTRAINT [AK_Product_CompanyId_ProductId] UNIQUE ([CompanyId], [ProductId]),
    CONSTRAINT [CK_Product_LeadTimeDays] CHECK (LeadTimeDays IS NULL OR LeadTimeDays BETWEEN 0 AND 365),
    CONSTRAINT [FK_Product_Company_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [dbo].[Company] ([CompanyId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Product_ImportBatch_CreatedByImportBatchId] FOREIGN KEY ([CreatedByImportBatchId]) REFERENCES [dbo].[ImportBatch] ([ImportBatchId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[RecommendationInputBatch] (
    [RecommendationId] bigint NOT NULL,
    [ImportBatchId] bigint NOT NULL,
    [CompanyId] int NOT NULL,
    CONSTRAINT [PK_RecommendationInputBatch] PRIMARY KEY ([RecommendationId], [ImportBatchId]),
    CONSTRAINT [FK_RecommendationInputBatch_ImportBatch_CompanyId_ImportBatchId] FOREIGN KEY ([CompanyId], [ImportBatchId]) REFERENCES [dbo].[ImportBatch] ([CompanyId], [ImportBatchId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_RecommendationInputBatch_Recommendation_CompanyId_RecommendationId] FOREIGN KEY ([CompanyId], [RecommendationId]) REFERENCES [dbo].[Recommendation] ([CompanyId], [RecommendationId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[RecommendationItem] (
    [RecommendationItemId] bigint NOT NULL IDENTITY,
    [CompanyId] int NOT NULL,
    [RecommendationId] bigint NOT NULL,
    [WarehouseId] int NOT NULL,
    [ProductId] int NOT NULL,
    [FindingType] varchar(30) NOT NULL,
    [StockSnapshotId] bigint NOT NULL,
    [QuantityOnHand] decimal(18,3) NOT NULL,
    [QuantityOnOrder] decimal(18,3) NULL,
    [SalesQtyInWindow] decimal(18,3) NOT NULL,
    [SalesRecordCount] int NOT NULL,
    [AvgDailySales] decimal(18,6) NULL,
    [LeadTimeDays] smallint NULL,
    [LeadTimeSource] nvarchar(15) NULL,
    [DaysOfCover] decimal(10,2) NULL,
    [ReorderPointQty] decimal(18,3) NULL,
    [SuggestedOrderQty] decimal(18,3) NULL,
    [ConfidenceLevel] varchar(30) NULL,
    [LimitationsText] nvarchar(500) NULL,
    [CalculationTraceJson] nvarchar(max) NOT NULL,
    [ExplanationText] nvarchar(max) NULL,
    [ExplanationSource] varchar(30) NULL,
    [ExplanationModel] nvarchar(100) NULL,
    [ExplanationGeneratedAt] datetime2 NULL,
    [DecisionStatus] varchar(30) NOT NULL,
    [ApprovedQuantity] decimal(18,3) NULL,
    [DecidedByUserId] int NULL,
    [DecidedAt] datetime2 NULL,
    [DecisionNote] nvarchar(500) NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_RecommendationItem] PRIMARY KEY ([RecommendationItemId]),
    CONSTRAINT [CK_RecommendationItem_ApprovedQuantity] CHECK (ApprovedQuantity IS NULL OR ApprovedQuantity >= 0),
    CONSTRAINT [CK_RecommendationItem_Confidence] CHECK (ConfidenceLevel IS NULL OR ConfidenceLevel IN ('High','Medium','Low')),
    CONSTRAINT [CK_RecommendationItem_Decision] CHECK (DecisionStatus IN ('Pending','Accepted','Modified','Rejected')),
    CONSTRAINT [CK_RecommendationItem_ExplanationSource] CHECK (ExplanationSource IS NULL OR ExplanationSource IN ('Template','AI')),
    CONSTRAINT [CK_RecommendationItem_FindingType] CHECK (FindingType IN ('StockoutRisk','Overstock','SlowMover','InsufficientData')),
    CONSTRAINT [CK_RecommendationItem_LeadTimeSource] CHECK (LeadTimeSource IS NULL OR LeadTimeSource IN ('Product','CompanyDefault')),
    CONSTRAINT [CK_RecommendationItem_SuggestedOrderQty] CHECK (SuggestedOrderQty IS NULL OR SuggestedOrderQty >= 0),
    CONSTRAINT [CK_RecommendationItem_Trace] CHECK (ISJSON(CalculationTraceJson) = 1),
    CONSTRAINT [FK_RecommendationItem_Product_CompanyId_ProductId] FOREIGN KEY ([CompanyId], [ProductId]) REFERENCES [dbo].[Product] ([CompanyId], [ProductId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_RecommendationItem_Recommendation_CompanyId_RecommendationId] FOREIGN KEY ([CompanyId], [RecommendationId]) REFERENCES [dbo].[Recommendation] ([CompanyId], [RecommendationId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_RecommendationItem_Warehouse_CompanyId_WarehouseId] FOREIGN KEY ([CompanyId], [WarehouseId]) REFERENCES [dbo].[Warehouse] ([CompanyId], [WarehouseId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[SalesRecord] (
    [SalesRecordId] bigint NOT NULL IDENTITY,
    [CompanyId] int NOT NULL,
    [WarehouseId] int NOT NULL,
    [ProductId] int NOT NULL,
    [SaleDate] date NOT NULL,
    [Quantity] decimal(18,3) NOT NULL,
    [NetAmount] decimal(18,2) NULL,
    [DocumentNumber] nvarchar(50) NULL,
    [LineNumber] int NULL,
    [ImportBatchId] bigint NOT NULL,
    [ImportRowId] bigint NOT NULL,
    [RecordStatus] varchar(30) NOT NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_SalesRecord] PRIMARY KEY ([SalesRecordId]),
    CONSTRAINT [CK_SalesRecord_LineNumber] CHECK (DocumentNumber IS NULL OR LineNumber IS NOT NULL),
    CONSTRAINT [CK_SalesRecord_Quantity] CHECK (Quantity <> 0),
    CONSTRAINT [CK_SalesRecord_RecordStatus] CHECK (RecordStatus IN ('Active','Superseded','Reverted')),
    CONSTRAINT [FK_SalesRecord_ImportRow_ImportRowId] FOREIGN KEY ([ImportRowId]) REFERENCES [dbo].[ImportRow] ([ImportRowId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_SalesRecord_Product_CompanyId_ProductId] FOREIGN KEY ([CompanyId], [ProductId]) REFERENCES [dbo].[Product] ([CompanyId], [ProductId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_SalesRecord_Warehouse_CompanyId_WarehouseId] FOREIGN KEY ([CompanyId], [WarehouseId]) REFERENCES [dbo].[Warehouse] ([CompanyId], [WarehouseId]) ON DELETE NO ACTION
);
GO

CREATE TABLE [dbo].[StockSnapshot] (
    [StockSnapshotId] bigint NOT NULL IDENTITY,
    [CompanyId] int NOT NULL,
    [WarehouseId] int NOT NULL,
    [ProductId] int NOT NULL,
    [AsOfDate] date NOT NULL,
    [QuantityOnHand] decimal(18,3) NOT NULL,
    [QuantityOnOrder] decimal(18,3) NULL,
    [UnitCost] decimal(18,4) NULL,
    [MinStockQty] decimal(18,3) NULL,
    [ImportBatchId] bigint NOT NULL,
    [ImportRowId] bigint NOT NULL,
    [RecordStatus] varchar(30) NOT NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_StockSnapshot] PRIMARY KEY ([StockSnapshotId]),
    CONSTRAINT [AK_StockSnapshot_CompanyId_StockSnapshotId] UNIQUE ([CompanyId], [StockSnapshotId]),
    CONSTRAINT [CK_StockSnapshot_MinStockQty] CHECK (MinStockQty IS NULL OR MinStockQty >= 0),
    CONSTRAINT [CK_StockSnapshot_OnOrder] CHECK (QuantityOnOrder IS NULL OR QuantityOnOrder >= 0),
    CONSTRAINT [CK_StockSnapshot_RecordStatus] CHECK (RecordStatus IN ('Active','Superseded','Reverted')),
    CONSTRAINT [CK_StockSnapshot_UnitCost] CHECK (UnitCost IS NULL OR UnitCost >= 0),
    CONSTRAINT [FK_StockSnapshot_ImportRow_ImportRowId] FOREIGN KEY ([ImportRowId]) REFERENCES [dbo].[ImportRow] ([ImportRowId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_StockSnapshot_Product_CompanyId_ProductId] FOREIGN KEY ([CompanyId], [ProductId]) REFERENCES [dbo].[Product] ([CompanyId], [ProductId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_StockSnapshot_Warehouse_CompanyId_WarehouseId] FOREIGN KEY ([CompanyId], [WarehouseId]) REFERENCES [dbo].[Warehouse] ([CompanyId], [WarehouseId]) ON DELETE NO ACTION
);
GO

CREATE UNIQUE INDEX [IX_AppUser_Email] ON [dbo].[AppUser] ([Email]);
GO

CREATE INDEX [IX_AuditLog_ActorUserId_OccurredAt] ON [dbo].[AuditLog] ([ActorUserId], [OccurredAt]);
GO

CREATE INDEX [IX_AuditLog_CompanyId_EntityType_EntityId_OccurredAt] ON [dbo].[AuditLog] ([CompanyId], [EntityType], [EntityId], [OccurredAt]);
GO

CREATE INDEX [IX_AuditLog_CompanyId_OccurredAt] ON [dbo].[AuditLog] ([CompanyId], [OccurredAt]);
GO

CREATE INDEX [IX_CompanyUser_UserId] ON [dbo].[CompanyUser] ([UserId]);
GO

CREATE UNIQUE INDEX [IX_ImportBatch_CompanyId_ImportType_FileSha256] ON [dbo].[ImportBatch] ([CompanyId], [ImportType], [FileSha256]) WHERE [Status] IN ('Uploaded','Validated','Committed');
GO

CREATE INDEX [IX_ImportBatch_CompanyId_ImportType_UploadedAt] ON [dbo].[ImportBatch] ([CompanyId], [ImportType], [UploadedAt]);
GO

CREATE INDEX [IX_ImportBatch_UploadedByUserId] ON [dbo].[ImportBatch] ([UploadedByUserId]);
GO

CREATE INDEX [IX_ImportRow_CompanyId_ImportBatchId] ON [dbo].[ImportRow] ([CompanyId], [ImportBatchId]);
GO

CREATE UNIQUE INDEX [IX_ImportRow_ImportBatchId_RowNumber] ON [dbo].[ImportRow] ([ImportBatchId], [RowNumber]);
GO

CREATE INDEX [IX_ImportRow_ImportBatchId_Status] ON [dbo].[ImportRow] ([ImportBatchId], [Status]);
GO

CREATE INDEX [IX_ImportRowIssue_ImportBatchId_Severity_Code] ON [dbo].[ImportRowIssue] ([ImportBatchId], [Severity], [Code]);
GO

CREATE INDEX [IX_ImportRowIssue_ImportRowId] ON [dbo].[ImportRowIssue] ([ImportRowId]);
GO

CREATE INDEX [IX_Product_CompanyId_Barcode] ON [dbo].[Product] ([CompanyId], [Barcode]) WHERE [Barcode] IS NOT NULL;
GO

CREATE UNIQUE INDEX [IX_Product_CompanyId_Sku] ON [dbo].[Product] ([CompanyId], [Sku]);
GO

CREATE INDEX [IX_Product_CreatedByImportBatchId] ON [dbo].[Product] ([CreatedByImportBatchId]);
GO

CREATE INDEX [IX_Recommendation_CompanyId_GeneratedAt] ON [dbo].[Recommendation] ([CompanyId], [GeneratedAt]);
GO

CREATE INDEX [IX_Recommendation_SupersededByRecommendationId] ON [dbo].[Recommendation] ([SupersededByRecommendationId]);
GO

CREATE INDEX [IX_RecommendationInputBatch_CompanyId_ImportBatchId] ON [dbo].[RecommendationInputBatch] ([CompanyId], [ImportBatchId]);
GO

CREATE INDEX [IX_RecommendationInputBatch_CompanyId_RecommendationId] ON [dbo].[RecommendationInputBatch] ([CompanyId], [RecommendationId]);
GO

CREATE INDEX [IX_RecommendationItem_CompanyId_ProductId] ON [dbo].[RecommendationItem] ([CompanyId], [ProductId]);
GO

CREATE INDEX [IX_RecommendationItem_CompanyId_RecommendationId] ON [dbo].[RecommendationItem] ([CompanyId], [RecommendationId]);
GO

CREATE INDEX [IX_RecommendationItem_CompanyId_WarehouseId] ON [dbo].[RecommendationItem] ([CompanyId], [WarehouseId]);
GO

CREATE INDEX [IX_RecommendationItem_RecommendationId_FindingType_DecisionStatus] ON [dbo].[RecommendationItem] ([RecommendationId], [FindingType], [DecisionStatus]);
GO

CREATE UNIQUE INDEX [IX_RecommendationItem_RecommendationId_WarehouseId_ProductId] ON [dbo].[RecommendationItem] ([RecommendationId], [WarehouseId], [ProductId]);
GO

CREATE INDEX [IX_SalesRecord_CompanyId_ProductId_WarehouseId_SaleDate] ON [dbo].[SalesRecord] ([CompanyId], [ProductId], [WarehouseId], [SaleDate]) INCLUDE ([Quantity], [NetAmount]) WHERE [RecordStatus] = 'Active';
GO

CREATE UNIQUE INDEX [IX_SalesRecord_CompanyId_WarehouseId_DocumentNumber_LineNumber] ON [dbo].[SalesRecord] ([CompanyId], [WarehouseId], [DocumentNumber], [LineNumber]) WHERE [RecordStatus] = 'Active' AND [DocumentNumber] IS NOT NULL AND [LineNumber] IS NOT NULL;
GO

CREATE INDEX [IX_SalesRecord_ImportBatchId] ON [dbo].[SalesRecord] ([ImportBatchId]);
GO

CREATE UNIQUE INDEX [IX_SalesRecord_ImportRowId] ON [dbo].[SalesRecord] ([ImportRowId]);
GO

CREATE INDEX [IX_StockSnapshot_CompanyId_ProductId_WarehouseId_AsOfDate] ON [dbo].[StockSnapshot] ([CompanyId], [ProductId], [WarehouseId], [AsOfDate]) INCLUDE ([QuantityOnHand], [QuantityOnOrder]) WHERE [RecordStatus] = 'Active';
GO

CREATE UNIQUE INDEX [IX_StockSnapshot_CompanyId_WarehouseId_ProductId_AsOfDate] ON [dbo].[StockSnapshot] ([CompanyId], [WarehouseId], [ProductId], [AsOfDate]) WHERE [RecordStatus] = 'Active';
GO

CREATE INDEX [IX_StockSnapshot_ImportBatchId] ON [dbo].[StockSnapshot] ([ImportBatchId]);
GO

CREATE UNIQUE INDEX [IX_StockSnapshot_ImportRowId] ON [dbo].[StockSnapshot] ([ImportRowId]);
GO

CREATE UNIQUE INDEX [IX_Warehouse_CompanyId_Code] ON [dbo].[Warehouse] ([CompanyId], [Code]);
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261212185044_InitialCreate', N'8.0.11');
GO

COMMIT;
GO
