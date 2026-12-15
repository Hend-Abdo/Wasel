# Wasel — Distribution Intelligence Platform

Wasel is an early-stage AI-assisted operations platform for Egyptian wholesale and distribution companies.

## Current repository structure

- `frontend/`: React + Vite frontend (`index.html`, `package.json`, `package-lock.json`, `vite.config.js`, `src/`).
- `backend/Wasel.Api/`: ASP.NET Core 8 Web API starter.
- `docs/`: project documentation.
  - [`docs/PRODUCT_BRIEF.md`](docs/PRODUCT_BRIEF.md): MVP scope and product direction.
  - [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md): current and planned technical architecture.
  - [`docs/DATABASE_DESIGN.md`](docs/DATABASE_DESIGN.md): proposed SQL Server database design for the MVP (draft for review, not implemented).
  - [`docs/CLAUDE_FIRST_TASK.md`](docs/CLAUDE_FIRST_TASK.md): initial review brief for coding assistants.
- `CLAUDE.md`: product and implementation rules for coding assistants (kept in the repository root).
- `.github/workflows/ci.yml`: CI that builds the frontend (in `frontend/`) and the backend (in `backend/Wasel.Api/`).

## Current milestone

The frontend is a prototype using clearly labelled sample data; it does not call the API yet. The API now reads a real PostgreSQL database: the schema, the EF Core migration and the CSV import pipeline work, and four endpoints return figures calculated from the imported data. Authentication, the recommendation engine and the AI assistant are not built. The demo dataset is generated (see [`data/DERIVATION.md`](data/DERIVATION.md)), so nothing here is a real company's data. Do not use these figures for business decisions.

## Run the frontend

Requirements: Node.js 20.19+ or 22.12+ (required by Vite 8).

From the repository root:

```bash
cd frontend
npm install
npm run dev
```

Open http://localhost:5173. The dev server is pinned to this port because the API's CORS policy only allows this exact origin; if the port is already in use, Vite exits with an error instead of switching ports. Open the app at `localhost`, not `127.0.0.1`: browsers treat `http://127.0.0.1:5173` as a different origin and block its requests to the API.

To check that the production build works (from `frontend/`):

```bash
npm run build
```

## Run the backend

Requirements: .NET 8 SDK.

From the repository root:

```bash
cd backend/Wasel.Api
dotnet restore
dotnet run
```

There is no `launchSettings.json` or URL configuration, so the API listens on `http://localhost:5000` (HTTP only) in the Production environment by default. Check it with:

```bash
curl http://localhost:5000/api/health
```

Swagger UI is only enabled when `ASPNETCORE_ENVIRONMENT` is `Development`; the project has no `launchSettings.json`, so set it yourself if you need Swagger, for example `ASPNETCORE_ENVIRONMENT=Development dotnet run` (macOS/Linux). To check that the project compiles:

```bash
dotnet build
```

The first restore needs access to NuGet (it downloads `Swashbuckle.AspNetCore`). The SQL Server schema, the EF Core migration and the CSV import pipeline now exist (see below); authentication, the recommendation engine and the API wiring beyond two read endpoints are not built yet.

## Database

Wasel runs on PostgreSQL 16. The schema, the migration, the import pipeline and every query are described in
[docs/SQL_LOAD.md](docs/SQL_LOAD.md). Requirements: Docker for the database, the .NET 8 SDK, and Python 3 if you want to generate the demo data
file yourself (the script needs no packages).

```bash
# 1. the database: PostgreSQL 16, database/user/password all "wasel"
docker compose up -d

# 2. the schema (install the EF tool once if "dotnet ef" is not a known command)
dotnet tool install --global dotnet-ef --version 8.0.11
cd backend/Wasel.Api
dotnet ef database update

# 3. the demo data: write the three CSV files once, then load them (warehouses first, then stock, then sales)
python3 ../../data/generate_demo_data.py
dotnet run -- import --company "Wasel Demo Distribution" \
  --warehouses ../../data/warehouses_to_create.csv \
  --stock ../../data/stock_2026-09-30.csv \
  --sales ../../data/sales_2026-07-01_to_2026-09-30.csv \
  --asof 2026-09-30 --days 92

# 4. run it and read the numbers
dotnet run
curl "http://localhost:5000/api/stock-health?asOf=2026-09-30&days=92"
```

A sales file never creates products, so stock comes before sales.

The endpoints, all read-only and all calculated from the database:

| Endpoint | What it answers |
|---|---|
| `GET /api/health` | Is the API up, and which provider and database is it talking to. |
| `GET /api/imports` | Which files were imported, their row counts, status and commit time. |
| `GET /api/stock-health?asOf=2026-09-30&days=92` | Per warehouse: units on hand, stock value, how many products sit below their minimum, how many had no sale, days of cover. |
| `GET /api/stockout-risk?asOf=2026-09-30&days=92&take=50` | Product/warehouse pairs that run out before a replacement can arrive, banded out/critical/high/medium/ok. |
| `GET /api/replenishment?asOf=2026-09-30&days=92&targetCoverDays=30&take=50` | What to order, how much, and what it costs, with an urgent/soon/plan priority. |
| `GET /api/slow-moving?asOf=2026-09-30&days=92&slowCoverDays=180&take=50` | Stock that is not selling: pairs with no sale in the window, or more than `slowCoverDays` of cover, with the capital tied up in them and the date each last sold. |
| `GET /api/excess-stock?asOf=2026-09-30&days=92&targetCoverDays=90&take=50` | Units held above `targetCoverDays` of cover, valued at cost. Pairs that sold nothing are left out; they are the slow-moving report's business. |
| `GET /api/assistant/tools` | The five tools the assistant can call, and their parameters. |
| `POST /api/assistant/ask` | Body `{"question": "..."}`. Answers from one of the five tools; every figure in the answer comes from the database. |
| `POST /api/imports/preview?type=stock` | Upload a CSV as `multipart/form-data` (field `file`). Validates it with the same rules as the loader, then rolls back, so nothing is written. `type=sales` for a sales file. |
| `POST /api/imports?type=stock` | Upload and commit the same file. A file with any error row is validated but never committed. |
| `GET /api/stock-health/export?asOf=2026-09-30&days=92` | The same stock health table as a CSV, with a totals row, for a review file. |
| `GET /api/replenishment/export?asOf=2026-09-30&days=92&targetCoverDays=30&priority=urgent` | The replenishment list as a CSV a buyer can check and approve. The file starts with the parameters it was produced with, so it can be audited later. |

Every report takes `asOf`; leave it out and the API uses the newest stock snapshot in the database, not today's date, so a fresh install returns the demo period's numbers rather than an empty report.

### The assistant

`POST /api/assistant/ask` answers questions about stockouts, what to order, slow-moving stock, excess stock and stock value. The model,
when one is configured, can only answer through five tools that run the same queries the dashboard
uses, so no figure can be invented: the answer carries the tool that produced it and the facts it
returned.

**No model key is configured in this build.** Without one the assistant uses a deterministic router over
the same five tools, and `GET /api/assistant/status` reports `configured: false`. To connect a model,
set one of these and restart the API:

| Setting | Environment variable | Example |
|---|---|---|
| `Assistant:BaseUrl` | `WASEL_LLM_BASE_URL` | `https://api.openai.com/v1` |
| `Assistant:Model` | `WASEL_LLM_MODEL` | `gpt-4.1-mini` |
| `Assistant:ApiKey` | `WASEL_LLM_API_KEY` | your provider key |

Any provider that speaks the OpenAI chat-completions shape works the same way: OpenAI, Azure OpenAI,
OpenRouter, Groq, Together, Mistral, or a local Ollama or vLLM endpoint. The client is in
`backend/Wasel.Api/Assistant/LanguageModelClient.cs`; it sends the tool definitions, runs whichever tool
the model asks for, and sends the result back. If the provider fails, the assistant falls back to the
deterministic router and says so in the answer's `model` field.

The connection string is `ConnectionStrings:Wasel` in `backend/Wasel.Api/appsettings.json`, or the
`WASEL_CONNECTION` environment variable. `Database:Provider` (or `WASEL_PROVIDER`) selects `Postgres` (default)
or `SqlServer`. The demo files are generated by `data/generate_demo_data.py`; see
[`data/DERIVATION.md`](data/DERIVATION.md).

## Product direction

Start with a focused workflow: inventory risk and demand visibility for distributors. Expand only after validating the workflow with real operators.

---

## Phase 2: sign-in, roles, the Gemini assistant, and the inventory API

### What changed

- **Authentication.** Register a company (`POST /api/auth/register`), sign in (`POST /api/auth/login`),
  and the API returns an HS256 JWT carrying the user, their company and their role. Passwords are
  hashed with PBKDF2-HMAC-SHA256 (210,000 iterations, per-password salt); five failed attempts lock
  the account for 15 minutes. Every data endpoint requires the token.
- **Roles.** `Owner`, `OperationsManager`, `WarehouseManager`, `SalesSupervisor`. Reports and the
  assistant are readable by all four; imports need Owner/Operations/warehouse management; adding or
  deactivating people is Owner only.
- **Tenant isolation.** The company comes from the token and nowhere else. The EF query filters on
  `WaselDbContext` are the second line of defence. A second company sees zero rows and cannot fetch
  another company's product or import batch (404), which `scripts/verify-api.sh` checks.
- **The assistant is a real tool-calling agent.** With `WASEL_LLM_*` set it calls Google Gemini's
  native `generateContent` API with the five tools (`stock_health`, `stockout_risk`,
  `replenishment`, `slow_moving`, `excess_stock`). The model chooses the tool and writes the
  explanation; every figure comes from the tool result. The model can pass `days`,
  `target_cover_days`, `slow_cover_days` and `as_of` to a tool. It answers in English or Arabic,
  keeps the thread for follow-ups, says plainly when data is unavailable, and never executes a
  purchase. Without a key (or if the provider fails) the deterministic router answers instead.
- **Inventory API.** `GET /api/products` (search, category, warehouse, status, sort, paging),
  `GET /api/products/{id}` (per-warehouse stock), `GET /api/warehouses`.
- **Import integrity.** A file whose SHA-256 fingerprint already belongs to the company is refused
  with `409` and the existing batch id, instead of a database constraint error. `GET /api/imports/{id}`
  returns the batch with its issues and sample rows.
- **Exports.** `stock-health`, `replenishment`, `stockout-risk`, `slow-moving`, `excess-stock`.
- **Frontend.** Sign-in and registration screens, a token-carrying API client, a real Inventory page
  with filters and a per-warehouse panel, import history with batch detail, an assistant thread that
  keeps context, and a CSV button on every report. The approved visual design is unchanged.

### Environment variables and the model key

`.env.example` at the repository root is the template. Copy it, fill it in, and keep the result local:

```bash
cp .env.example .env      # .env is gitignored; never commit it
```

The API reads **ordinary process environment variables**. It does not parse `.env` itself, and `docker compose` only reads `.env` for its own substitution. So when you run the API directly, load the file into the shell first:

```bash
set -a; source .env; set +a
cd backend/Wasel.Api && dotnet run
```

`WASEL_LLM_API_KEY` is the one that needs a real secret. Without it the assistant still answers, using its deterministic router instead of the model. A key belongs only in your local `.env`: not in `.env.example`, not in any commit, not in a `VITE_` variable (those are compiled into the browser bundle).

The API reads:

| Variable | Purpose |
| --- | --- |
| `WASEL_CONNECTION` | PostgreSQL connection string |
| `WASEL_JWT_KEY` | JWT signing key (any long random string). Without it a random key is generated per process and tokens stop working on restart. |
| `WASEL_SEED_DEMO` / `WASEL_SEED_OWNER_EMAIL` / `WASEL_SEED_OWNER_PASSWORD` | Optional local seed of one owner account. Off unless `true`. |
| `WASEL_LLM_PROVIDER` | `gemini` (native API) or `openai` (any OpenAI-compatible endpoint) |
| `WASEL_LLM_MODEL` | Defaults to `gemini-2.5-flash`. That is deliberate: the backend computes every figure in SQL and the model only chooses a tool and explains what it is handed, so a larger model adds cost without adding accuracy. |
| `WASEL_LLM_BASE_URL` | e.g. `https://generativelanguage.googleapis.com/v1beta` |
| `WASEL_LLM_API_KEY` | the provider key. Backend only, never a `VITE_` variable. |
| `WASEL_LLM_THINKING` | `low`, `high`, or empty for the model default |
| `WASEL_EMBEDDING_MODEL` | Defaults to `gemini-embedding-001`, which returns 3072 dimensions. Changing it is safe: passages embedded with the old model are searched by keyword rather than compared against incompatible vectors. |
| `WASEL_LOCKOUT_ATTEMPTS` / `WASEL_LOCKOUT_WINDOW_MINUTES` / `WASEL_LOCKOUT_MINUTES` | Failed sign-in attempts allowed from one address, the window they are counted over, and how long that address is stopped. Defaults 10 / 15 / 15. |
| `WASEL_ACCOUNT_LOCKOUT_MINUTES` | How long one account stays locked after five failed passwords. Default 15. |

The frontend reads only `VITE_API_URL`.

### Run it

One sequence, from the root of the repository. Copy the block, change the three values marked in
`.env`, and it works. Every command below is written from the repository root on purpose.

**1. Environment**

```bash
cp .env.example .env
```

Open `.env` and set three things:

- `WASEL_JWT_KEY` - any long random string. Generate one with `openssl rand -base64 48`.
- `WASEL_SEED_DEMO=true` and `WASEL_SEED_OWNER_PASSWORD` - the owner account you will sign in with.
- `WASEL_LLM_API_KEY` - optional. Without it the assistant answers from its rules engine.

`.env` is gitignored. Never commit it.

**2. Database**

PostgreSQL 16, either way:

```bash
docker compose up -d          # A: if Docker is installed
```

or use a PostgreSQL 16 you already run, with a database and user both named `wasel`, and leave
`WASEL_CONNECTION` in `.env` pointing at it. The default in `.env.example` is
`Host=localhost;Port=5432;Database=wasel;Username=wasel;Password=wasel`.

**3. Schema, demo data, then the API**

The generator writes into `data/` wherever you run it from. The import reads its CSV paths relative
to `backend/Wasel.Api`, so the sequence changes directory once, on purpose.

```bash
set -a; source .env; set +a                 # the API reads process environment variables, not the file
python3 data/generate_demo_data.py          # from the repository root
dotnet tool install --global dotnet-ef --version 8.*   # once; 8.x matches the net8.0 projects
cd backend/Wasel.Api
dotnet ef database update
dotnet run -- import --company "Wasel Demo Distribution" \
  --warehouses ../../data/warehouses_to_create.csv \
  --stock ../../data/stock_2026-09-30.csv \
  --sales ../../data/sales_2026-07-01_to_2026-09-30.csv
dotnet run                                  # API on http://localhost:5000
```

Order matters: the import creates the company, and the demo owner joins the first company it finds,
so the import runs before the API's first start with `WASEL_SEED_DEMO=true`. If you start the API
first, you get a company with an owner and no stock, and the import adds a second company.

**4. Frontend, in a second terminal**

Node 20.19 or newer is required (`frontend/package.json` declares `^20.19.0 || >=22.12.0`); 22 or 24
LTS is the safe choice.

```bash
cd frontend && npm install && npm run dev   # http://localhost:5173
```

Sign in with the email and password from `.env`. You should land on the Overview with the imported
figures.

**On Windows, in PowerShell.** The same steps, written for PowerShell, which is what most Windows
laptops will use:

```powershell
Copy-Item .env.example .env
# edit .env: WASEL_JWT_KEY, WASEL_SEED_DEMO=true, WASEL_SEED_OWNER_PASSWORD
Get-Content .env | ForEach-Object {
  if ($_ -match '^\s*([A-Z_]+)=(.*)$') { [Environment]::SetEnvironmentVariable($matches[1], $matches[2].Trim('"'), 'Process') }
}
python data/generate_demo_data.py
dotnet tool install --global dotnet-ef --version 8.*
cd backend/Wasel.Api
dotnet ef database update
dotnet run -- import --company "Wasel Demo Distribution" --warehouses ../../data/warehouses_to_create.csv --stock ../../data/stock_2026-09-30.csv --sales ../../data/sales_2026-07-01_to_2026-09-30.csv
dotnet run
```

The `Get-Content` loop is the PowerShell equivalent of `set -a; source .env`: it loads each line into
the process environment, which is what the API actually reads. Those variables last only for that
window, so run the migration, the import and the API from the same window; a new window needs the
loop again. Then open a second PowerShell window for `cd frontend; npm install; npm run dev`.

Four things that catch people on Windows:

- **`dotnet ef` after install.** `dotnet tool install --global` writes to `%USERPROFILE%\.dotnet\tools`.
  Open a new terminal after installing, or that folder is not on `PATH` yet and `dotnet ef` reports
  "command not found".
- **Python.** If `python` is not recognised, the Windows launcher is usually `py`, so run
  `py data/generate_demo_data.py`.
- **The verification script is bash.** `scripts/verify-api.sh` needs Git Bash or WSL; it will not run
  in PowerShell. Everything it checks can also be done by hand with the API running.
- **Port 5432.** Keep the default PostgreSQL port during install. If something else already uses it,
  change `WASEL_CONNECTION` in `.env` to match instead of moving the database.

**Proven paths.** Step 3 was verified end to end on a fresh clone against a local PostgreSQL 16 on
port 5432, including the import, the seed and a real sign-in. Docker was not available where that
verification ran, so the `docker compose` line is the one step that has not been exercised here; it
is the official `postgres:16` image with the same database name, user and password the default
connection string expects.

### Documents and the assistant

The assistant can read documents a company uploads - supplier price lists, contracts, delivery notes - and answer questions about them, quoting the passage with its file name and page. Upload from the Documents page; PDF, plain text, markdown and csv are accepted, up to 8 MB. A PDF with no selectable text (a scan) is refused rather than stored as nothing.

Two rules hold by construction, not by prompt wording:

- Inventory figures come only from SQL. The five inventory tools never read a document.
- Document answers come only from retrieved passages. The document tool has no access to a stock query, and every passage it returns carries its file name and page.

A question that needs both calls both tools and keeps the two sources separate in the answer.

**How search works.** Chunks of about 1,200 characters are stored in PostgreSQL with their page number. When `WASEL_LLM_API_KEY` is set, each chunk also gets an embedding from Gemini's `gemini-embedding-001` (3,072 dimensions) and a question is ranked by cosine similarity, nudged towards a passage that contains the exact words asked about; without a key the search ranks by keyword alone, so the feature works either way. Embeddings are stored as a `double precision[]` column and similarity is computed in the API, unless the optional vector index below is enabled.

**Keyword matching, in Arabic and English.** Words are compared after folding the spelling differences that mean the same thing: Arabic diacritics and tatweel are dropped, the alef and ya variants collapse to one letter, a ta marbuta matches a ha, a leading `ال` is ignored, Arabic-Indic digits become 0-9, and case and punctuation do not matter. A word that carries no subject never scores, a rare word counts for more than a common one, and an exact phrase gets a small bonus. At most two passages from the same page are quoted while other pages still have answers, so one dense page cannot fill the whole reply.

**The optional vector index (pgvector).** Nothing requires it. The migrations store embeddings as an ordinary array and the API compares them, which runs on any PostgreSQL 16 with no extension at all - that is the path the demo laptop takes. If you want the database to pick the nearest passages instead, install the extension and run `scripts/enable-pgvector.sql` once; it adds a `vector(3072)` column to `DocumentChunk`. The API checks at runtime and reports what it found on `GET /api/documents` under `vectorIndex`; with no extension, or with the column missing, it takes the array path and says why in `vectorIndex.detail`. `WASEL_PGVECTOR=off` forces the array path even when the column is there. No index is created on the column on purpose: pgvector's HNSW index stops at 2,000 dimensions, so at 3,072 the query is an exact scan, which is fast at this scale. If the corpus ever grows past a few hundred thousand passages, add a `halfvec(3072)` column with an HNSW index; the API's contract does not change.

### Password resets

There is no email service behind this deployment, so a reset never sends mail. The owner opens the Team page, picks a member and issues a one-time code. The code is ten characters in four-three-two groups, shown once, expires after 30 minutes, works once, and five wrong tries burn it. Only a hash of it is stored, so the database cannot be turned back into a reset. The owner hands the code over themselves and the person sets a new password from the "Set a new password" link on the sign-in screen. Anyone already signed in can change their own password with their current one. Every issue, completion and change writes an audit row.

If you later wire up a mail provider, the endpoint to replace is `POST /api/auth/users/{userId}/reset-code`; the code format, expiry and single-use rules are all in `Endpoints/AuthEndpoints.cs`.

### Test it

`scripts/verify-api.sh` runs 120 checks against a running API and a seeded database, including the document upload, the assistant's document tool and Arabic document questions. It is idempotent: it removes the people and documents it creates, so repeated runs do not pile up rows. One trap: the sign-in lockout is stored in the database, so if you run it in a tight loop the owner stays locked for the configured window. Give it a fresh window, or clear `FailedLoginCount` and `LockoutEndAt` on the owner row.


```bash
scripts/verify-api.sh http://localhost:5000 owner@wasel.local 'your-demo-password'
```

50 checks over HTTP: unauthenticated requests refused, reports and figures, inventory search and
detail, all five CSV exports, duplicate-import refusal, role enforcement, and cross-company isolation.

### Run the tests

```bash
cd backend/Wasel.Api.Tests && dotnet test
```

35 xunit tests, no database needed: the password hasher (a correct password verifies, a wrong one never
does, two hashes of the same password differ, a malformed stored hash fails closed) and the assistant
router (which tool each English and Arabic question maps to, and which tool wins when a question fits
two). The HTTP checks in `scripts/verify-api.sh` cover the parts that need a live database.
