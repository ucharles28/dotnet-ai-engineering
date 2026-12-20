# AI .NET Roadmap Monorepo

A production-oriented .NET 10 AI engineering monorepo tailored around fintech reliability patterns (idempotency, retries, auditability, structured validation, and observability).

## Repository Layout

- `stage-1/` — **Incident & Transfer Log Analyzer API** (`Microsoft.Extensions.AI`, `IChatClient`, SSE streaming, structured outputs, read-only ledger tool calling, Redis caching, retry/fallback resilience, and xUnit tests)
- `stage-2/` — **Core Banking Runbook & Postmortem Copilot** (`Microsoft.Extensions.DataIngestion`, `IEmbeddingGenerator`, `pgvector` hybrid search, grounded RAG Q&A with verified citations, SSE streaming, and Next.js + Tailwind UI)
- `stage-3/` — *Operations & Ledger Diagnostics MCP Server*
- `stage-4/` — *Automated Payment Dispute & Incident Triage Desk* (Multi-agent workflows)
- `stage-5/` — *Production AI Engineering* (.NET Aspire, OpenTelemetry, CI evals)
- `capstone/` — *Intelligent Financial Document-Processing Pipeline*

---

## Stage 1 — Incident & Transfer Log Analyzer API

### 1. Configure your Gemini API Key (via .NET User Secrets)

Never place API keys in `appsettings.json`. Store your Google AI Studio key in user secrets:

```powershell
dotnet user-secrets set "AI:ApiKey" "<YOUR_GEMINI_API_KEY>" --project stage-1/src/IncidentAnalyzer.Api
```

### 2. Optional: Enable Redis AI Response Caching

Start local Redis via Docker Compose and point `AI:RedisConnectionString` at it (without this, the API uses in-memory `IDistributedCache` by default and always fails open if Redis is down):

```powershell
docker compose up -d
$env:AI__RedisConnectionString = "localhost:6379"
```

### 3. Run the API & Tests

```powershell
dotnet run --project stage-1/src/IncidentAnalyzer.Api
```

To run offline with the deterministic `Mock` provider:

```powershell
$env:AI__Provider = "Mock"
dotnet run --project stage-1/src/IncidentAnalyzer.Api
```

Run the deterministic offline xUnit test suite:

```powershell
dotnet test AI.Net.slnx
```

### 4. Endpoints

Use [stage-1/samples/transfer-logs.http](stage-1/samples/transfer-logs.http) in Visual Studio or VS Code:

- `GET /health` — Confirms active provider, primary/fallback models, and cache backend (`Memory`, `Redis`, or `Disabled`)
- `POST /api/incidents/analyze/stream` — Streams live SRE root-cause analysis over Server-Sent Events (`text/event-stream`)
- `POST /api/incidents/analyze` — Extracts a strongly typed `IncidentRecord` validated by deterministic fintech guardrails
- `POST /api/incidents/investigate` — Runs read-only ledger diagnostic tools (`LookupTransferById`, `GetTransferRetryHistory`, `GetChannelErrorSummary`) before synthesizing a grounded `IncidentRecord`

---

## Stage 2 — Core Banking Runbook & Postmortem Copilot

### 1. Configure your Gemini API Key (via .NET User Secrets)

```powershell
dotnet user-secrets set "Copilot:ApiKey" "<YOUR_GEMINI_API_KEY>" --project stage-2/src/RunbookCopilot.Api
```

### 2. Optional: Enable PostgreSQL + `pgvector` Storage

By default the API runs with the in-memory store (`Memory`). To persist chunks and HNSW vector / GIN full-text indexes in PostgreSQL + `pgvector`:

```powershell
docker compose up -d
$env:Copilot__StorageBackend = "PgVector"
```

### 3. Run the API (`http://localhost:5202`)

```powershell
dotnet run --project stage-2/src/RunbookCopilot.Api
```

To run offline with deterministic mock embeddings and chat responses:

```powershell
$env:Copilot__Provider = "Mock"
dotnet run --project stage-2/src/RunbookCopilot.Api
```

### 4. Run the Next.js + Tailwind Streaming UI (`http://localhost:3000`)

```powershell
cd stage-2/web
npm.cmd install
npm.cmd run dev
```

Copy `stage-2/web/.env.local.example` to `stage-2/web/.env.local` if your API runs on a non-default URL.

### 5. Key Endpoints

- `GET /health` — Active provider, chat/fallback/embedding models, storage backend, and document/chunk counts
- `POST /api/documents/ingest-seed` — Ingests the 5 built-in banking runbooks & postmortems (SHA-256 idempotent)
- `POST /api/documents/ingest` & `POST /api/documents/ingest-pdf` — Ingests Markdown or PDF runbooks with metadata
- `GET /api/documents` & `GET /api/documents/{documentId}/chunks` — Lists indexed runbooks and chunk previews
- `POST /api/search` — Hybrid (RRF), Semantic, or Keyword search with metadata filtering (`channel`, `errorCode`, `institutionType`, `documentType`)
- `POST /api/ask` — Buffered grounded RAG Q&A with deterministic citation verification
- `POST /api/ask/stream` — W3C Server-Sent Events (`sources` → `token` → `completed`) for the streaming UI
