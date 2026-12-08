# AI .NET Roadmap Monorepo

A production-oriented .NET 10 AI engineering monorepo tailored around fintech reliability patterns (idempotency, retries, auditability, structured validation, and observability).

## Repository Layout

- `stage-1/` — **Incident & Transfer Log Analyzer API** (`Microsoft.Extensions.AI`, `IChatClient`, SSE streaming, structured outputs, tool calling, Redis middleware)
- `stage-2/` — *Core Banking Runbook & Postmortem Copilot* (RAG + PostgreSQL `pgvector`)
- `stage-3/` — *Operations & Ledger Diagnostics MCP Server*
- `stage-4/` — *Automated Payment Dispute & Incident Triage Desk* (Multi-agent workflows)
- `stage-5/` — *Production AI Engineering* (.NET Aspire, OpenTelemetry, CI evals)
- `capstone/` — *Intelligent Financial Document-Processing Pipeline*

---

## Stage 1 — Milestone 1 Quickstart

### 1. Configure your Gemini API Key (via .NET User Secrets)

Never place API keys in `appsettings.json`. Store your rotated Google AI Studio key in user secrets:

```powershell
dotnet user-secrets set "AI:ApiKey" "<YOUR_ROTATED_GEMINI_API_KEY>" --project stage-1/src/IncidentAnalyzer.Api
```

### 2. Run the API

```powershell
dotnet run --project stage-1/src/IncidentAnalyzer.Api
```

To test offline without hitting an external LLM:

```powershell
$env:AI__Provider = "Mock"
dotnet run --project stage-1/src/IncidentAnalyzer.Api
```

### 3. Try the Endpoints

Use `stage-1/samples/transfer-logs.http` or `Invoke-RestMethod` / `curl`:

- `GET /health` — Confirms active provider and model configuration
- `POST /api/incidents/analyze/stream` — Streams live root-cause analysis over Server-Sent Events (`text/event-stream`)
