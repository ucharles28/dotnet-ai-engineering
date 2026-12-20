"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import { AnswerRenderer } from "@/components/AnswerRenderer";
import { CitationPanel } from "@/components/CitationPanel";
import { IngestModal } from "@/components/IngestModal";
import {
  API_BASE_URL,
  askRunbooksStream,
  getHealth,
  listDocuments,
  searchRunbooks,
  type AskMetadata,
  type CitationItem,
  type CitationVerificationReport,
  type HealthResponse,
  type HybridSearchResponse,
  type RunbookDocumentRecord,
  type SearchFilter,
  type SearchMode,
} from "@/lib/api";

type WorkspaceTab = "copilot" | "inspector";
type StreamPhase = "idle" | "retrieving" | "streaming" | "done" | "cancelled" | "error";

const CHANNELS = [
  "All",
  "NIP-Outward",
  "NIP-Inward",
  "POS-Acquiring",
  "MobileBanking",
  "CoreLedger",
] as const;

const INSTITUTIONS = [
  "All",
  "CommercialBank",
  "MicrofinanceBank",
  "PaymentServiceBank",
  "General",
] as const;

const PRESET_QUESTIONS = [
  {
    label: "POS DE39=91 Spike",
    prompt: "POS ISO-8583 DE39=91 — what caused the spike and what is the remediation?",
  },
  {
    label: "NIP HTTP-504 Debit",
    prompt: "NIP outward transfer returned HTTP 504 after debit. Should we auto-reverse?",
  },
  {
    label: "Mobile 409 Conflict",
    prompt: "MobileBanking 409 idempotency payload mismatch — how do we resolve it safely?",
  },
  {
    label: "EOD Reconciliation SQL",
    prompt: "Show the EOD ledger reconciliation SQL check for pending suspense items.",
  },
  {
    label: "Out-of-Scope Refusal",
    prompt: "How do we configure Kubernetes HPA autoscaling for Kafka consumers?",
  },
] as const;

function formatOptionalScore(value: number | null, digits = 3): string {
  if (value === null || Number.isNaN(value)) return "—";
  return value.toFixed(digits);
}

export default function HomePage() {
  const [health, setHealth] = useState<HealthResponse | null>(null);
  const [healthError, setHealthError] = useState<string | null>(null);
  const [documents, setDocuments] = useState<RunbookDocumentRecord[]>([]);
  const [isIngestOpen, setIsIngestOpen] = useState(false);

  const [workspaceTab, setWorkspaceTab] = useState<WorkspaceTab>("copilot");
  const [question, setQuestion] = useState("");
  const [mode, setMode] = useState<SearchMode>("Hybrid");
  const [channel, setChannel] = useState<string>("All");
  const [institutionType, setInstitutionType] = useState<string>("All");
  const [errorCode, setErrorCode] = useState("");
  const [topK, setTopK] = useState<number>(4);

  const [phase, setPhase] = useState<StreamPhase>("idle");
  const [streamError, setStreamError] = useState<string | null>(null);
  const [answer, setAnswer] = useState("");
  const [citations, setCitations] = useState<CitationItem[]>([]);
  const [retrievalMs, setRetrievalMs] = useState<number | null>(null);
  const [insufficientEvidence, setInsufficientEvidence] = useState(false);
  const [verification, setVerification] = useState<CitationVerificationReport | null>(null);
  const [metadata, setMetadata] = useState<AskMetadata | null>(null);
  const [activeCitationIndex, setActiveCitationIndex] = useState<number | null>(null);

  const [searchResult, setSearchResult] = useState<HybridSearchResponse | null>(null);
  const [searchBusy, setSearchBusy] = useState(false);
  const [searchError, setSearchError] = useState<string | null>(null);

  const abortRef = useRef<AbortController | null>(null);

  const refreshStatus = useCallback(async () => {
    try {
      const [h, docs] = await Promise.all([getHealth(), listDocuments()]);
      setHealth(h);
      setDocuments(docs);
      setHealthError(null);
    } catch (err) {
      setHealth(null);
      setHealthError(
        err instanceof Error
          ? err.message
          : `Unable to reach RunbookCopilot.Api at ${API_BASE_URL}`
      );
    }
  }, []);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const [h, docs] = await Promise.all([getHealth(), listDocuments()]);
        if (!cancelled) {
          setHealth(h);
          setDocuments(docs);
          setHealthError(null);
        }
      } catch (err) {
        if (!cancelled) {
          setHealth(null);
          setHealthError(
            err instanceof Error
              ? err.message
              : `Unable to reach RunbookCopilot.Api at ${API_BASE_URL}`
          );
        }
      }
    })();

    return () => {
      cancelled = true;
      abortRef.current?.abort();
    };
  }, []);

  function buildFilter(): SearchFilter | null {
    const filter: SearchFilter = {};
    if (channel !== "All") filter.channel = channel;
    if (institutionType !== "All") filter.institutionType = institutionType;
    if (errorCode.trim()) filter.errorCode = errorCode.trim();
    return Object.keys(filter).length > 0 ? filter : null;
  }

  function resetFilters() {
    setMode("Hybrid");
    setChannel("All");
    setInstitutionType("All");
    setErrorCode("");
    setTopK(4);
  }

  async function runAsk(overridePrompt?: string) {
    const prompt = (overridePrompt ?? question).trim();
    if (!prompt) return;

    if (overridePrompt) {
      setQuestion(overridePrompt);
    }

    abortRef.current?.abort();
    const controller = new AbortController();
    abortRef.current = controller;

    setWorkspaceTab("copilot");
    setPhase("retrieving");
    setStreamError(null);
    setAnswer("");
    setCitations([]);
    setRetrievalMs(null);
    setInsufficientEvidence(false);
    setVerification(null);
    setMetadata(null);
    setActiveCitationIndex(null);

    try {
      await askRunbooksStream(
        {
          question: prompt,
          topK,
          mode,
          filter: buildFilter(),
        },
        {
          onSources: (evt) => {
            setCitations(evt.citations);
            setRetrievalMs(evt.retrievalMs);
            setPhase("streaming");
          },
          onToken: (evt) => {
            setAnswer((prev) => prev + evt.delta);
          },
          onCompleted: (evt) => {
            setInsufficientEvidence(evt.insufficientEvidence);
            setVerification(evt.verification);
            setMetadata(evt.metadata);
            setPhase("done");
          },
        },
        controller.signal
      );

      setPhase((prev) => (prev === "retrieving" || prev === "streaming" ? "done" : prev));
    } catch (err) {
      if (err instanceof DOMException && err.name === "AbortError") {
        setPhase("cancelled");
        return;
      }

      setPhase("error");
      setStreamError(
        err instanceof Error ? err.message : "Unexpected error while streaming answer."
      );
    } finally {
      if (abortRef.current === controller) {
        abortRef.current = null;
      }
    }
  }

  async function runSearch(overridePrompt?: string) {
    const query = (overridePrompt ?? question).trim();
    if (!query) return;

    if (overridePrompt) {
      setQuestion(overridePrompt);
    }

    setWorkspaceTab("inspector");
    setSearchBusy(true);
    setSearchError(null);

    try {
      const result = await searchRunbooks({
        query,
        topK,
        mode,
        filter: buildFilter(),
      });
      setSearchResult(result);
    } catch (err) {
      setSearchError(err instanceof Error ? err.message : "Hybrid search failed.");
    } finally {
      setSearchBusy(false);
    }
  }

  function handleCancelStream() {
    abortRef.current?.abort();
  }

  function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (workspaceTab === "inspector") {
      void runSearch();
    } else {
      void runAsk();
    }
  }

  const isBusyStreaming = phase === "retrieving" || phase === "streaming";

  return (
    <div className="min-h-screen bg-slate-950 text-slate-100">
      <header className="sticky top-0 z-30 border-b border-slate-800 bg-slate-950/90 backdrop-blur">
        <div className="mx-auto flex max-w-7xl flex-wrap items-center justify-between gap-3 px-4 py-3 sm:px-6">
          <div className="flex items-center gap-3">
            <div className="flex h-9 w-9 items-center justify-center rounded-lg border border-emerald-500/40 bg-emerald-500/15 font-mono text-sm font-bold text-emerald-300">
              RC
            </div>
            <div>
              <h1 className="text-base font-semibold tracking-tight text-slate-50">
                Core Banking Runbook Copilot
              </h1>
              <p className="text-xs text-slate-400">
                Stage 2 · Grounded RAG &amp; Hybrid Search (
                <span className="font-mono text-slate-300">{API_BASE_URL}</span>)
              </p>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            {health ? (
              <div className="flex flex-wrap items-center gap-2 rounded-full border border-emerald-500/30 bg-emerald-500/10 px-3 py-1 text-[11px] text-emerald-200">
                <span className="h-2 w-2 rounded-full bg-emerald-400" />
                <span className="font-mono font-medium">
                  {health.provider}/{health.chatModelId}
                </span>
                <span className="text-slate-400">·</span>
                <span className="font-mono text-cyan-200">{health.storageBackend}</span>
                <span className="text-slate-400">·</span>
                <span className="font-mono text-slate-100">
                  {health.documentCount} docs / {health.chunkCount} chunks
                </span>
              </div>
            ) : (
              <div className="flex items-center gap-1.5 rounded-full border border-rose-500/40 bg-rose-500/10 px-3 py-1 text-[11px] text-rose-200">
                <span className="h-2 w-2 rounded-full bg-rose-400" />
                API Offline
              </div>
            )}

            <button
              type="button"
              onClick={() => void refreshStatus()}
              title="Refresh API health and indexed documents"
              className="rounded-lg border border-slate-700 bg-slate-900 px-2.5 py-1.5 text-xs text-slate-300 transition hover:bg-slate-800 hover:text-white"
            >
              Refresh
            </button>

            <button
              type="button"
              onClick={() => setIsIngestOpen(true)}
              className="rounded-lg bg-emerald-500 px-3 py-1.5 text-xs font-semibold text-slate-950 transition hover:bg-emerald-400"
            >
              Manage Runbooks
            </button>
          </div>
        </div>
      </header>

      <main className="mx-auto flex max-w-7xl flex-col gap-4 px-4 py-5 sm:px-6">
        {healthError && (
          <div className="rounded-xl border border-rose-500/40 bg-rose-500/10 px-4 py-3 text-xs text-rose-100">
            <p className="font-semibold">RunbookCopilot.Api is unreachable</p>
            <p className="mt-1 text-rose-200/90">
              {healthError}. Start the backend with{" "}
              <code className="rounded bg-slate-950/70 px-1.5 py-0.5 font-mono text-emerald-300">
                dotnet run --project stage-2/src/RunbookCopilot.Api
              </code>{" "}
              and click Refresh.
            </p>
          </div>
        )}

        {health && health.documentCount === 0 && (
          <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-amber-500/35 bg-amber-500/10 px-4 py-3 text-xs text-amber-100">
            <p>
              No runbooks are indexed in <span className="font-mono">{health.storageBackend}</span>{" "}
              yet. Seed the 5 banking runbooks to test hybrid retrieval and grounded answers.
            </p>
            <button
              type="button"
              onClick={() => setIsIngestOpen(true)}
              className="rounded-lg border border-amber-400/50 bg-amber-400/20 px-3 py-1.5 font-semibold text-amber-100 transition hover:bg-amber-400/30"
            >
              Seed / Ingest Runbooks
            </button>
          </div>
        )}

        <section className="rounded-xl border border-slate-800 bg-slate-900/70 p-4">
          <div className="flex flex-wrap items-end gap-3">
            <div>
              <label className="mb-1 block text-[11px] font-medium uppercase tracking-wider text-slate-400">
                Search Mode
              </label>
              <div className="inline-flex rounded-lg border border-slate-700 bg-slate-950 p-0.5">
                {(["Hybrid", "Semantic", "Keyword"] as const).map((option) => (
                  <button
                    key={option}
                    type="button"
                    onClick={() => setMode(option)}
                    className={`rounded-md px-3 py-1.5 text-xs font-medium transition ${
                      mode === option
                        ? "bg-cyan-500/20 text-cyan-200 ring-1 ring-cyan-500/40"
                        : "text-slate-400 hover:text-slate-200"
                    }`}
                  >
                    {option}
                  </button>
                ))}
              </div>
            </div>

            <div>
              <label className="mb-1 block text-[11px] font-medium uppercase tracking-wider text-slate-400">
                Channel
              </label>
              <select
                value={channel}
                onChange={(e) => setChannel(e.target.value)}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-1.5 text-xs text-slate-100 focus:border-emerald-400 focus:outline-none"
              >
                {CHANNELS.map((ch) => (
                  <option key={ch} value={ch}>
                    {ch}
                  </option>
                ))}
              </select>
            </div>

            <div>
              <label className="mb-1 block text-[11px] font-medium uppercase tracking-wider text-slate-400">
                Institution
              </label>
              <select
                value={institutionType}
                onChange={(e) => setInstitutionType(e.target.value)}
                className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-1.5 text-xs text-slate-100 focus:border-emerald-400 focus:outline-none"
              >
                {INSTITUTIONS.map((inst) => (
                  <option key={inst} value={inst}>
                    {inst}
                  </option>
                ))}
              </select>
            </div>

            <div className="min-w-[130px]">
              <label className="mb-1 block text-[11px] font-medium uppercase tracking-wider text-slate-400">
                Error Code
              </label>
              <input
                type="text"
                value={errorCode}
                onChange={(e) => setErrorCode(e.target.value)}
                placeholder="e.g. HTTP-504"
                className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-1.5 font-mono text-xs text-slate-100 placeholder:text-slate-500 focus:border-emerald-400 focus:outline-none"
              />
            </div>

            <div>
              <label className="mb-1 block text-[11px] font-medium uppercase tracking-wider text-slate-400">
                TopK
              </label>
              <select
                value={topK}
                onChange={(e) => setTopK(Number(e.target.value))}
                className="rounded-lg border border-slate-700 bg-slate-950 px-2.5 py-1.5 font-mono text-xs text-slate-100 focus:border-emerald-400 focus:outline-none"
              >
                {[2, 4, 6, 8].map((k) => (
                  <option key={k} value={k}>
                    {k}
                  </option>
                ))}
              </select>
            </div>

            <button
              type="button"
              onClick={resetFilters}
              className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-1.5 text-xs text-slate-300 transition hover:bg-slate-800 hover:text-white"
            >
              Reset
            </button>
          </div>

          <div className="mt-3 flex flex-wrap items-center gap-2 border-t border-slate-800/80 pt-3">
            <span className="text-[11px] font-medium uppercase tracking-wider text-slate-500">
              Quick Ask:
            </span>
            {PRESET_QUESTIONS.map((preset) => (
              <button
                key={preset.label}
                type="button"
                onClick={() => {
                  if (workspaceTab === "inspector") {
                    void runSearch(preset.prompt);
                  } else {
                    void runAsk(preset.prompt);
                  }
                }}
                className="rounded-full border border-slate-700 bg-slate-950/70 px-3 py-1 text-[11px] text-slate-300 transition hover:border-emerald-500/50 hover:bg-emerald-500/10 hover:text-emerald-200"
              >
                {preset.label}
              </button>
            ))}
          </div>
        </section>

        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="inline-flex rounded-lg border border-slate-800 bg-slate-900 p-1">
            <button
              type="button"
              onClick={() => setWorkspaceTab("copilot")}
              className={`rounded-md px-3.5 py-1.5 text-xs font-medium transition ${
                workspaceTab === "copilot"
                  ? "bg-emerald-500/20 text-emerald-300 ring-1 ring-emerald-500/40"
                  : "text-slate-400 hover:text-slate-200"
              }`}
            >
              Ask Copilot (Streaming RAG)
            </button>
            <button
              type="button"
              onClick={() => setWorkspaceTab("inspector")}
              className={`rounded-md px-3.5 py-1.5 text-xs font-medium transition ${
                workspaceTab === "inspector"
                  ? "bg-cyan-500/20 text-cyan-200 ring-1 ring-cyan-500/40"
                  : "text-slate-400 hover:text-slate-200"
              }`}
            >
              Hybrid Search Inspector
            </button>
          </div>

          {phase !== "idle" && workspaceTab === "copilot" && (
            <div className="flex items-center gap-2 text-xs text-slate-400">
              <span
                className={`h-2 w-2 rounded-full ${
                  phase === "retrieving"
                    ? "animate-pulse bg-cyan-400"
                    : phase === "streaming"
                      ? "animate-pulse bg-emerald-400"
                      : phase === "done"
                        ? "bg-emerald-400"
                        : phase === "cancelled"
                          ? "bg-amber-400"
                          : "bg-rose-400"
                }`}
              />
              <span>
                {phase === "retrieving" && "Retrieving runbook excerpts..."}
                {phase === "streaming" && "Streaming grounded answer..."}
                {phase === "done" && "Completed & verified"}
                {phase === "cancelled" && "Stream cancelled"}
                {phase === "error" && "Request failed"}
              </span>
            </div>
          )}
        </div>

        <form onSubmit={handleSubmit} className="rounded-xl border border-slate-800 bg-slate-900/70 p-3">
          <div className="flex flex-col gap-3 sm:flex-row">
            <textarea
              rows={2}
              value={question}
              onChange={(e) => setQuestion(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter" && !e.shiftKey) {
                  e.preventDefault();
                  if (workspaceTab === "inspector") {
                    void runSearch();
                  } else {
                    void runAsk();
                  }
                }
              }}
              placeholder={
                workspaceTab === "inspector"
                  ? "Enter a search query to compare RRF Hybrid, Semantic, and Keyword rankings..."
                  : "Ask about NIP 504 timeouts, POS DE39=91 spikes, Mobile 409 conflicts, or EOD reconciliation SQL..."
              }
              className="flex-1 resize-none rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-100 placeholder:text-slate-500 focus:border-emerald-400 focus:outline-none"
            />
            <div className="flex shrink-0 items-stretch gap-2 sm:flex-col sm:justify-center">
              {workspaceTab === "copilot" ? (
                <>
                  <button
                    type="submit"
                    disabled={!question.trim() || isBusyStreaming}
                    className="rounded-lg bg-emerald-500 px-5 py-2 text-xs font-semibold text-slate-950 transition hover:bg-emerald-400 disabled:cursor-not-allowed disabled:opacity-50"
                  >
                    {isBusyStreaming ? "Streaming..." : "Ask Copilot"}
                  </button>
                  {isBusyStreaming && (
                    <button
                      type="button"
                      onClick={handleCancelStream}
                      className="rounded-lg border border-rose-500/50 bg-rose-500/15 px-5 py-1.5 text-xs font-medium text-rose-200 transition hover:bg-rose-500/25"
                    >
                      Stop
                    </button>
                  )}
                </>
              ) : (
                <button
                  type="submit"
                  disabled={!question.trim() || searchBusy}
                  className="rounded-lg bg-cyan-500 px-5 py-2 text-xs font-semibold text-slate-950 transition hover:bg-cyan-400 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  {searchBusy ? "Searching..." : "Run Search"}
                </button>
              )}
            </div>
          </div>
        </form>

        {workspaceTab === "copilot" ? (
          <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
            <section className="flex flex-col rounded-xl border border-slate-800 bg-slate-900/70 p-4 lg:col-span-7 xl:col-span-8">
              <div className="mb-3 flex items-center justify-between border-b border-slate-800 pb-2.5">
                <h2 className="text-sm font-semibold text-slate-100">
                  Grounded Answer
                </h2>
                <span className="font-mono text-[11px] text-slate-400">
                  Click inline <span className="text-cyan-300">[n]</span> pills to inspect evidence
                </span>
              </div>

              {streamError && (
                <div className="mb-3 rounded-lg border border-rose-500/40 bg-rose-500/10 px-3 py-2 text-xs text-rose-200">
                  {streamError}
                </div>
              )}

              {phase === "idle" && !answer ? (
                <div className="flex flex-1 flex-col items-center justify-center rounded-lg border border-dashed border-slate-700/80 bg-slate-950/40 px-6 py-14 text-center">
                  <p className="text-sm font-medium text-slate-200">
                    Ready to diagnose core banking incidents
                  </p>
                  <p className="mt-1 max-w-md text-xs text-slate-400">
                    Select one of the quick-ask presets above or type a runbook
                    question. Responses stream over SSE from{" "}
                    <code className="font-mono text-emerald-300">POST /api/ask/stream</code>{" "}
                    with deterministic inline citation verification.
                  </p>
                </div>
              ) : phase === "retrieving" && !answer ? (
                <div className="flex flex-col gap-3 py-8">
                  <div className="h-3 w-2/3 animate-pulse rounded bg-slate-800" />
                  <div className="h-3 w-full animate-pulse rounded bg-slate-800" />
                  <div className="h-3 w-5/6 animate-pulse rounded bg-slate-800" />
                </div>
              ) : (
                <AnswerRenderer
                  answer={answer}
                  isStreaming={phase === "streaming"}
                  insufficientEvidence={insufficientEvidence}
                  verification={verification}
                  metadata={metadata}
                  activeCitationIndex={activeCitationIndex}
                  onSelectCitation={setActiveCitationIndex}
                  totalCitations={citations.length}
                />
              )}
            </section>

            <div className="lg:col-span-5 xl:col-span-4">
              <CitationPanel
                citations={citations}
                retrievalMs={retrievalMs}
                activeCitationIndex={activeCitationIndex}
                onSelectCitation={setActiveCitationIndex}
                verification={verification}
              />
            </div>
          </div>
        ) : (
          <section className="rounded-xl border border-slate-800 bg-slate-900/70 p-4">
            <div className="mb-3 flex flex-wrap items-center justify-between gap-2 border-b border-slate-800 pb-2.5">
              <div>
                <h2 className="text-sm font-semibold text-slate-100">
                  Raw Hybrid Search Inspector
                </h2>
                <p className="text-xs text-slate-400">
                  Inspect <span className="font-mono text-cyan-300">SemanticRank</span>,{" "}
                  <span className="font-mono text-amber-300">KeywordRank</span>, and Reciprocal Rank
                  Fusion scores side-by-side
                </p>
              </div>
              {searchResult && (
                <div className="flex flex-wrap gap-3 font-mono text-[11px] text-slate-400">
                  <span>
                    mode: <span className="text-cyan-300">{searchResult.mode}</span>
                  </span>
                  <span>
                    store: <span className="text-slate-200">{searchResult.storageBackend}</span>
                  </span>
                  <span>
                    hits: <span className="text-slate-200">{searchResult.totalHits}</span>
                  </span>
                  <span>
                    elapsed: <span className="text-emerald-300">{searchResult.elapsedMs}ms</span>
                  </span>
                </div>
              )}
            </div>

            {searchError && (
              <div className="mb-3 rounded-lg border border-rose-500/40 bg-rose-500/10 px-3 py-2 text-xs text-rose-200">
                {searchError}
              </div>
            )}

            {!searchResult ? (
              <div className="rounded-lg border border-dashed border-slate-700/80 bg-slate-950/40 px-6 py-12 text-center text-xs text-slate-400">
                Run a query to inspect raw chunk retrieval scores across{" "}
                <span className="font-mono text-slate-200">Hybrid</span>,{" "}
                <span className="font-mono text-slate-200">Semantic</span>, and{" "}
                <span className="font-mono text-slate-200">Keyword</span> modes.
              </div>
            ) : searchResult.hits.length === 0 ? (
              <div className="rounded-lg border border-dashed border-slate-700/80 bg-slate-950/40 px-6 py-12 text-center text-xs text-slate-400">
                No matching chunks found for this query and filter combination.
              </div>
            ) : (
              <div className="space-y-3">
                {searchResult.hits.map((hit, idx) => (
                  <article
                    key={hit.chunkId}
                    className="rounded-lg border border-slate-800 bg-slate-950/60 p-3.5"
                  >
                    <div className="flex flex-wrap items-start justify-between gap-2">
                      <div>
                        <div className="flex items-center gap-2">
                          <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[11px] font-semibold text-emerald-300">
                            #{idx + 1}
                          </span>
                          <h3 className="text-sm font-medium text-slate-100">
                            {hit.title} — {hit.sectionTitle}
                          </h3>
                        </div>
                        <p className="mt-0.5 font-mono text-[11px] text-slate-400">
                          {hit.sourceFile} · {hit.chunkId}
                        </p>
                      </div>

                      <div className="flex flex-wrap gap-2 font-mono text-[11px]">
                        <span className="rounded border border-emerald-500/30 bg-emerald-500/10 px-2 py-0.5 text-emerald-300">
                          RRF {formatOptionalScore(hit.fusedScore, 4)}
                        </span>
                        <span className="rounded border border-cyan-500/30 bg-cyan-500/10 px-2 py-0.5 text-cyan-200">
                          Sem {formatOptionalScore(hit.semanticScore, 3)}
                          {hit.semanticRank !== null ? ` (#${hit.semanticRank})` : ""}
                        </span>
                        <span className="rounded border border-amber-500/30 bg-amber-500/10 px-2 py-0.5 text-amber-200">
                          KW {formatOptionalScore(hit.keywordScore, 3)}
                          {hit.keywordRank !== null ? ` (#${hit.keywordRank})` : ""}
                        </span>
                      </div>
                    </div>

                    <div className="mt-2 flex flex-wrap gap-1.5">
                      <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[10px] text-cyan-200">
                        {hit.metadata.channel}
                      </span>
                      <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[10px] text-amber-200">
                        {hit.metadata.errorCode}
                      </span>
                      <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[10px] text-slate-300">
                        {hit.metadata.institutionType}
                      </span>
                      <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[10px] text-slate-400">
                        {hit.metadata.documentType}
                      </span>
                    </div>

                    <pre className="mt-2.5 max-h-48 overflow-y-auto whitespace-pre-wrap rounded border border-slate-800 bg-slate-950 p-2.5 font-sans text-xs leading-relaxed text-slate-300">
                      {hit.content}
                    </pre>
                  </article>
                ))}
              </div>
            )}
          </section>
        )}
      </main>

      <IngestModal
        isOpen={isIngestOpen}
        onClose={() => setIsIngestOpen(false)}
        documents={documents}
        onDocumentsChanged={refreshStatus}
      />
    </div>
  );
}
