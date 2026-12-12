# Database schema, data load and read endpoints

This branch turns [DATABASE_DESIGN.md](DATABASE_DESIGN.md) into a schema, a working import pipeline and the
read endpoints the dashboard needs, and proves all of it against a real database engine.

## What is in it

| Path | What it is |
|---|---|
| `backend/Wasel.Api/Domain/Entities.cs` | The fourteen tables as EF Core entities, plus the enumerations stored as strings. |
| `backend/Wasel.Api/Data/WaselDbContext.cs` | The mapping: tenant-safe composite foreign keys, unique and partial indexes, check constraints, JSON validity checks, concurrency tokens, tenant query filters. |
| `backend/Wasel.Api/Data/WaselDbContextFactory.cs` | Design-time factory so `dotnet ef` works without starting the web host. |
| `backend/Wasel.Api/Migrations/` | `InitialCreate`, generated for PostgreSQL. |
| `docs/sql/InitialCreate.sql` | The same model as a T-SQL script, for a SQL Server instance. |
| `backend/Wasel.Api/Import/` | CSV reader, the import service, and the command line entry point. |
| `backend/Wasel.Api/Queries/` | `StockHealthQuery`, `StockoutRiskQuery`, `ReplenishmentQuery`. |
| `backend/Wasel.Api/Program.cs` | Provider selection, service registration, the four read endpoints and the `import` mode. |
| `docker-compose.yml` | PostgreSQL 16 with the credentials the default connection string expects. |
| `data/` | The demo dataset and the seeded script that generates it, see [../data/DERIVATION.md](../data/DERIVATION.md). |

## The engine: PostgreSQL 16

The schema, the migration, the import and every query were run against **PostgreSQL 16.2**, a real server
process, not an in-memory or file-based stand-in. `Database:Provider` (or `WASEL_PROVIDER`) selects the provider:
`Postgres` is the default, `SqlServer` is still wired.

**What this proves.** The migration creates the schema, the constraints and the indexes on a real engine; the
importer commits 117,637 rows through the real schema with its constraints enforced; the aggregation queries run
as SQL on that engine and return the numbers below.

**What it does not prove.** That the T-SQL script in `docs/sql/InitialCreate.sql` runs on SQL Server. There is no
SQL Server instance behind any of this. If SQL Server is the target for the course, that first
`dotnet ef database update` (or `sqlcmd -i docs/sql/InitialCreate.sql`) on a laptop with LocalDB is still an
unproven step, and the migration in this repository is the PostgreSQL one.

## Running it

```bash
docker compose up -d                      # PostgreSQL 16 on localhost:5432, database/user/password "wasel"
cd backend/Wasel.Api
dotnet ef database update                 # the schema
dotnet run -- import \
  --company "Wasel Demo Distribution" \
  --warehouses ../../data/warehouses_to_create.csv \
  --stock ../../data/stock_2026-09-30.csv \
  --sales ../../data/sales_2026-07-01_to_2026-09-30.csv \
  --asof 2026-09-30 --days 92
dotnet run                                # http://localhost:5000
```

The connection string is `ConnectionStrings:Wasel` in `appsettings.json` or the `WASEL_CONNECTION` environment
variable; the provider is `Database:Provider` or `WASEL_PROVIDER`. `dotnet run -- import` migrates first when the
provider is PostgreSQL, then creates the company and the ten warehouses, imports stock, imports sales, and prints
the stock health table. Order matters: a sales file never creates products, so every SKU in it must already exist.

## What was verified, with the numbers

Run against PostgreSQL 16.2 on an empty database, twice from scratch (the database was dropped and recreated
between runs to show the migration is repeatable).

Counts read back with `psql`, not from the importer's own report:

| Table | Rows |
|---|---|
| `Warehouse` | 10 |
| `Product` | 600 |
| `StockSnapshot` | 5,683 |
| `SalesRecord` | 111,954 |
| `ImportRow` | 117,637 |
| `ImportBatch` | 2 |

- Distinct sale dates: 92 (2026-07-01 to 2026-09-30). Distinct documents: 38,621.
- `stock_2026-09-30.csv`: 5,683 rows, 0 errors, 0 warnings, status `Committed`.
- `sales_2026-07-01_to_2026-09-30.csv`: 111,954 rows, 0 errors, 0 warnings, status `Committed`, about 35 seconds.
- Schema as created: 14 tables, 31 check constraints, 22 foreign keys, 15 primary keys, 6 unique constraints and
  6 partial indexes.

The read endpoints, called on the running API:

| Endpoint | Result |
|---|---|
| `GET /api/health` | `provider: Npgsql.EntityFrameworkCore.PostgreSQL`, `databaseReachable: true` |
| `GET /api/imports` | Stock 5,683 rows and Sales 111,954 rows, both `Committed` |
| `GET /api/stock-health?asOf=2026-09-30&days=92` | 10 warehouses, 434,936 units, EGP 107,388,852.58 of stock |
| `GET /api/stockout-risk?asOf=2026-09-30&days=92` | 5,683 stocked pairs, 5,553 with sales: out 171, critical 466, high 243, medium 213, ok 4,460, no sales 130 |
| `GET /api/replenishment?asOf=2026-09-30&days=92` | 1,787 lines, 34,849 units, EGP 8,527,434.08 |
| `GET /api/replenishment/export?asOf=2026-09-30&days=92` | A CSV of the same 1,787 lines; header records as-of date, window, target cover and the rule |
| `GET /api/replenishment/export?...&priority=urgent` | The 632 urgent lines only: 18,211 units, EGP 4,530,632.24 |
| `GET /api/stock-health/export?asOf=2026-09-30&days=92` | Ten warehouse rows plus a TOTAL row: 5,683 products, 434,936 units, EGP 107,388,852.58 |
| `GET /api/assistant/tools` | Five tools: `stock_health`, `stockout_risk`, `replenishment`, `slow_moving`, `excess_stock` |
| `POST /api/assistant/ask` | "Which products will run out first?" -> tool `stockout_risk`: 171 pairs out of stock, 466 critical, EGP 1,618,214 of stock in those items |
| `POST /api/imports/preview?type=stock` | 5-row file with two deliberate errors: 2 errors (`WAREHOUSE_UNKNOWN`, `INVALID_DATE`), status `Validated`, and the database unchanged (2 batches, 5,683 snapshots before and after) |
| `POST /api/imports?type=stock` | 3-row clean file: committed, 5,683 snapshots became 5,686, three of them dated 2026-10-31 |

Stock health, first two warehouses as the endpoint returns them (all ten follow the same shape):

```
BR01  New Cairo Hypermarket   600 SKUs   63,933 units   EGP 16,267,044.19   76 below min   66 no sales   105.5 days cover
BR02  Maadi Degla Market      563 SKUs   54,335 units   EGP 14,075,132.12   78 below min   67 no sales    90.8 days cover
```

The rejection paths from the import validation are unchanged and still carry their codes: `FILE_ALREADY_IMPORTED`,
`SNAPSHOT_ALREADY_EXISTS`, `WAREHOUSE_UNKNOWN`, `INVALID_DATE`, `EMPTY_REQUIRED_VALUE`, `INVALID_NUMBER`,
`DUPLICATE_KEY_IN_FILE`, `NEGATIVE_STOCK`, `NEGATIVE_ON_ORDER`, `SKU_UNKNOWN`, `ZERO_QUANTITY`, `FUTURE_DATE`.

## How the queries work

`StockoutRiskQuery` and `ReplenishmentQuery` aggregate the sales lines inside the database: one `GROUP BY`
warehouse and product over the 92-day window, joined to the stock snapshot for the requested date, the product
(lead time, supplier) and the warehouse (code, name). Days of cover is on hand divided by average daily sales, and
the band comes from comparing that with the product's lead time, falling back to the company default. The
replenishment line is `ceil(targetCoverDays x avgDailySales - onHand - onOrder)`, floored at zero.

The join, the filter and the `SUM` are SQL. The per-pair division and banding happen in the process over the 5,683
stock rows the query returns, because a division by a zero sale rate has to be handled explicitly.

**On these figures.** Every figure in this table except the two `POST /api/imports` rows was re-measured from the
running API against the current demo dataset on 2026-12-12. The demo data has been regenerated since the first import
test (real product names, and slow movers that sell occasionally rather than never), so those two rows record the
behaviour of that earlier test run - validation rejects the bad rows, the preview rolls back, the commit writes
exactly the rows it accepted - rather than quoting today's row totals. The pipeline did not change; only the sample
rows did. The older totals that appeared here before (602,089 units, EGP 148,805,639.95, 1,750 replenishment lines)
belonged to the first data generation and no longer match anything the API returns.

## The assistant

`AssistantService` holds five tools that wrap `StockHealthQuery`, `StockoutRiskQuery`,
`ReplenishmentQuery`, `SlowMovingQuery` and `ExcessStockQuery`. Every figure in an answer is read from a
tool result; the service composes the sentence and lists the facts it used.

Two ways to choose the tool:

- **A model, when a key is configured.** `LanguageModelClient` speaks the OpenAI chat-completions shape,
  so any compatible provider works by setting `Assistant:BaseUrl`, `Assistant:Model` and
  `Assistant:ApiKey` (or `WASEL_LLM_BASE_URL`, `WASEL_LLM_MODEL`, `WASEL_LLM_API_KEY`). The model is
  given the five tool definitions, asks for one, receives its JSON, and only then writes the answer.
- **The deterministic router, when no key is set.** Keyword matching picks the same tools, so the
  feature answers today. `GET /api/assistant/status` reports which path is live.

Verified without a provider key: a stub server speaking the same protocol returned a `stockout_risk`
tool call, the API ran the real query against PostgreSQL, sent the result back, and returned the
model's sentence with `tool: stockout_risk` and `model: openai-compatible / stub-model`. Killing the
stub mid-session produced the fallback answer with `model unavailable (...)` in the same field. What is
not verified: a call to a real provider, because there is no key in this environment.

## Uploading from the app

`POST /api/imports/preview` and `POST /api/imports` call the same `ImportService` the command line
uses, so the validation codes are identical. The preview opens a transaction, runs the full import
path and rolls it back, which is why a preview leaves no batch, row or snapshot behind; the commit
endpoint runs the same path and keeps it. The Import page in the frontend uses both: pick a file,
validate, read the issues, then import.

## Decisions worth knowing

- **Two providers, one model.** PostgreSQL is the default and the engine everything was proven on; SQL Server stays
  selectable. The model branches on the provider for the parts that differ: `rowversion` versus a plain concurrency
  token, `ISJSON` versus `pg_input_is_valid`, filtered indexes versus partial indexes, `dbo` versus the default
  schema. Check constraint text is written once with quoted identifiers and converted to `[brackets]` for SQL Server.
- **Timestamps are wall-clock.** The company's time zone is Africa/Cairo and these are business times, not instants,
  so PostgreSQL stores `timestamp without time zone` with a converter that drops the `Kind`. SQL Server stores the
  same values in `datetime2`, which carries no `Kind` at all.
- **Decimals stay exact.** `numeric(18,3)` and `numeric(18,4)` on PostgreSQL, `decimal(18,x)` on SQL Server. The
  `double` conversion in the model now applies to SQLite only.
- **One project, not two.** The loader is a mode of the API (`dotnet run -- import`), so the existing CI build
  compiles it and no workflow change was needed.
- **The demo tenant is configuration.** `Wasel:DemoCompanyId` stands in until sign-in exists (Q15). The company is
  never read from the request.

## Not done

- The frontend still renders its own sample data; it does not call these endpoints yet.
- Authentication, the recommendation tables and the AI assistant are not built. `Recommendation`,
  `RecommendationInputBatch` and `RecommendationItem` exist in the schema and are empty.
- The SQL Server path was not executed anywhere. Its script is generated from the same model, and that is all that
  can be said about it here.
