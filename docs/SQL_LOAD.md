# Database schema and data load

This branch turns the design in [DATABASE_DESIGN.md](DATABASE_DESIGN.md) into a schema and a working
import pipeline, and proves both against the real import files.

## What was added

| Path | What it is |
|---|---|
| `backend/Wasel.Api/Domain/Entities.cs` | The fourteen tables as EF Core entities, plus the enumerations stored as strings. |
| `backend/Wasel.Api/Data/WaselDbContext.cs` | The mapping: tenant-safe composite foreign keys, unique and filtered indexes, check constraints, JSON checks, row versions. |
| `backend/Wasel.Api/Data/WaselDbContextFactory.cs` | Design-time factory so `dotnet ef` works without starting the web host. |
| `backend/Wasel.Api/Migrations/` | `InitialCreate`, generated from the model. |
| `docs/sql/InitialCreate.sql` | The same migration as a T-SQL script, for creating the database by hand. |
| `backend/Wasel.Api/Import/` | CSV reader, the import service, and the command line entry point. |
| `backend/Wasel.Api/Queries/StockHealthQuery.cs` | Stock health per warehouse for one snapshot date. |
| `backend/Wasel.Api/Program.cs` | Connection string, service registration, `GET /api/imports`, `GET /api/stock-health`, and the `import` mode. |

The nine decisions from the review sheet are applied as recommended: one unit per product, a warehouse
required on every sales line, products created by the stock import, all-or-nothing commits, lead time per
product with a company fallback, the four roles from section 7.4 with no separation rule, `CompanyUser`
kept many to many, ASP.NET Core Identity for sign-in, and no personal-data handling for this build.

## Running it

Create the database, either way:

```bash
# from the API project
dotnet ef database update
# or run the script
sqlcmd -S "(localdb)\MSSQLLocalDB" -d Wasel -i docs/sql/InitialCreate.sql
```

Set the connection string in `appsettings.json` under `ConnectionStrings:Wasel`, or in the
`WASEL_CONNECTION` environment variable.

Load the files. Warehouses are created by an administrator, not by an import (BR-11), so the loader takes
them from a small CSV first:

```bash
dotnet run -- import \
  --company "Wasel Demo Distribution" \
  --warehouses warehouses_to_create.csv \
  --stock stock_2026-09-30.csv \
  --sales sales_2026-07-01_to_2026-09-30.csv \
  --asof 2026-09-30 --days 92
```

It prints a report per file (rows, valid, warnings, errors, status, issue counts by code) and then the
stock health table. The same data is available over HTTP: `GET /api/imports` and
`GET /api/stock-health?asOf=2026-09-30&days=92`.

Order matters: stock before sales. A sales file never creates products, so every SKU in it must already
exist, which is the `SKU_UNKNOWN` check.

## What was proven, and where

The build ran in a Linux container with the .NET 8 SDK and no SQL Server instance, so the two halves were
proven differently.

Proven against a live database engine (SQLite, same code, same files):

- `stock_2026-09-30.csv`: 5,683 rows, 0 errors, committed as batch 1, which created 600 products.
- `sales_2026-07-01_to_2026-09-30.csv`: 141,878 rows, 0 errors, committed as batch 2, in about a minute.
- `GET /api/stock-health` logic: the table below, produced by the same `StockHealthQuery` the endpoint calls.
- The rejection paths, each with its own code: `FILE_ALREADY_IMPORTED`, `SNAPSHOT_ALREADY_EXISTS`,
  `WAREHOUSE_UNKNOWN`, `INVALID_DATE`, `EMPTY_REQUIRED_VALUE`, `INVALID_NUMBER`, `DUPLICATE_KEY_IN_FILE`,
  `NEGATIVE_STOCK`, `NEGATIVE_ON_ORDER`, `SKU_UNKNOWN`, `ZERO_QUANTITY`, `FUTURE_DATE`. A file with any
  error row is left `Validated` and never committed.

Not proven: the migration was never executed against SQL Server, because no instance was available.
Instead `docs/sql/InitialCreate.sql` was parsed with Microsoft's own T-SQL parser
(`Microsoft.SqlServer.TransactSql.ScriptDom`, TSql160Parser): 52 batches, 0 syntax errors. That is a
syntax check, not a run. The first real `dotnet ef database update` on a laptop is the remaining step.

## Decisions worth knowing

- **One project, not two.** The loader is a mode of the API (`dotnet run -- import`), so the existing CI
  build compiles it and no workflow change was needed.
- **SQLite is supported for local verification only.** Column types, `ISJSON` checks, filtered indexes and
  `rowversion` are applied only when the provider is SQL Server. On SQLite, decimals are stored as
  `double` because SQLite cannot aggregate decimals in SQL. SQL Server keeps exact `decimal(18,3)` and
  `decimal(18,4)` columns, and the generated migration is unchanged by any of this.
- **Warnings do not block a commit in the command line.** The design requires an acknowledgement for
  warning rows; with no UI yet, the loader treats a command line run as acknowledged and reports the
  counts. The acknowledgement step belongs in the upload screen.
- **A rejected upload still leaves a batch row.** That is deliberate: the history shows what was refused
  and why. The consequence is that an identical file cannot be uploaded again while that batch is still
  `Validated`; a discard action is the missing piece.
- **The demo tenant is configuration, not a request parameter.** `Wasel:DemoCompanyId` stands in until
  sign-in exists (Q15). The company is never read from the body, query string or URL, per section 7.2.
- **One stock snapshot per warehouse per date.** Loading a second stock file for 2026-09-30 is refused
  with `SNAPSHOT_ALREADY_EXISTS`; a later date is a separate file.
- **`min_stock_qty` is stored as the customer's own minimum**, as the design says. The recommendation
  calculation computes its own reorder point and must not overwrite it.

## Stock health, as printed by the loader

```
WH     Warehouse                   SKUs      Units      Value EGP  Below min  No sales  Cover d
-----------------------------------------------------------------------------------------------
BR01   New Cairo Hypermarket        600     22,919      5,320,231          6       142     46.4
BR02   Maadi Degla Market           583     11,433      2,662,245         23       297     51.4
BR03   Nasr City Central            597     17,812      4,139,081         14       200     47.5
BR04   Sheikh Zayed Plaza           600     19,506      4,570,817         14       186     47.6
BR05   Dokki Express                504      6,259      1,439,396         25       329     52.2
BR06   Smouha Grand Store           598     17,340      4,097,027         13       227     52.7
BR07   Gleem Bay Market             569      9,499      2,285,206         27       296     47.2
BR08   Port Said Al-Sharq Hub       580     10,064      2,345,905         28       284     46.9
BR09   Port Fouad Express           483      5,363      1,214,785         28       320     49.3
BR10   Mansoura University Outlet   569      9,117      2,184,200         22       310     48.8
-----------------------------------------------------------------------------------------------
  5683                                     129,312     30,258,892        200      2591
```

`Cover d` is stock on hand divided by the average daily units sold in the window, so it is the number of
days the warehouse would last at that rate. `No sales` counts products with stock but no sale in the
92-day window; those are the slow movers.
