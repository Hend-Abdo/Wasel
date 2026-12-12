# Assistant and authentication: how it works

## The assistant

`POST /api/assistant/ask` takes `{ question, history? }` and returns the tool that answered, the
figures the tool returned, the rows behind them, and the sentence around them.

1. `AssistantService` builds the five tool definitions with typed parameters (`as_of`, `days`,
   `target_cover_days`, `slow_cover_days`) and sends the question to `LanguageModelClient`.
2. `LanguageModelClient` speaks either Google's native `generateContent` API (`provider=gemini`) or an
   OpenAI-compatible `/chat/completions` endpoint. For Gemini it sends `functionDeclarations`, keeps the
   `thoughtSignature` on each `functionCall` part (Gemini rejects the next turn without it), and returns
   the tool result as a `functionResponse`.
3. Each tool runs the same query class the dashboard uses, with the model's arguments clamped to sane
   ranges (window 7-365 days, target cover 7-180, slow threshold 30-720). The model never sees the
   database and never computes a figure: it sees the JSON the query returned.
4. If the provider fails, times out, or no key is configured, the deterministic router
   (`AssistantRouter.Choose`) picks the tool and a template writes the sentence over the same figures.
   The answer says which happened in `modelUsed` and `model`.

Why the native API rather than Gemini's OpenAI-compatibility layer: that layer rejects a tool round
trip which drops the thought signature (verified: HTTP 400 "Function call is missing a
thought_signature"), and the native path is where Google documents function calling. The
OpenAI-compatible path stays for other providers.

## Authentication and tenancy

- `POST /api/auth/register` creates a company and its first user as `Owner`; `POST /api/auth/login`
  returns a JWT. Claims: `sub`, `email`, `name`, `company_id`, `company_name`, `wasel_role`.
- `TenantContext.FromClaims` is the only place the company id is read. Endpoints assign it to
  `WaselDbContext.TenantCompanyId`, whose global query filters then scope every table by company.
- Policies: `ReadInventory` (all four roles), `ManageImports` (Owner, OperationsManager,
  WarehouseManager), `OwnerOnly`.
- The signing key is derived to 256 bits from `WASEL_JWT_KEY`, so any passphrase works and a short one
  cannot weaken HS256. With no key, a random one is generated and a warning is logged.
