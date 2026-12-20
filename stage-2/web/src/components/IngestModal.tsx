"use client";

import React, { useState } from "react";
import {
  ingestMarkdown,
  ingestPdf,
  ingestSeedRunbooks,
  type RunbookDocumentRecord,
  type SeedIngestionSummary,
} from "@/lib/api";

interface IngestModalProps {
  isOpen: boolean;
  onClose: () => void;
  documents: RunbookDocumentRecord[];
  onDocumentsChanged: () => Promise<void>;
}

type ModalTab = "seed" | "markdown" | "pdf";

const MARKDOWN_PLACEHOLDER = `---
title: ATM Dispense Error Reconciliation
institutionType: CommercialBank
channel: ATM-Switching
errorCode: DE39=96
documentType: Runbook
---

## Summary
Verify EJ log before reversing a partial dispense error.`;

export function IngestModal({
  isOpen,
  onClose,
  documents,
  onDocumentsChanged,
}: IngestModalProps) {
  const [tab, setTab] = useState<ModalTab>("seed");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [seedSummary, setSeedSummary] = useState<SeedIngestionSummary | null>(null);

  const [sourceFile, setSourceFile] = useState("");
  const [markdownContent, setMarkdownContent] = useState("");

  const [pdfFile, setPdfFile] = useState<File | null>(null);
  const [pdfTitle, setPdfTitle] = useState("");
  const [pdfChannel, setPdfChannel] = useState("");
  const [pdfInstitution, setPdfInstitution] = useState("");
  const [pdfErrorCode, setPdfErrorCode] = useState("");
  const [pdfDocType, setPdfDocType] = useState("Runbook");

  if (!isOpen) return null;

  async function handleSeed() {
    setBusy(true);
    setError(null);
    setStatusMessage(null);
    try {
      const summary = await ingestSeedRunbooks();
      setSeedSummary(summary);
      setStatusMessage(
        `Processed ${summary.totalFiles} seed files: ${summary.ingested} ingested, ${summary.updated} updated, ${summary.unchanged} unchanged (${summary.totalChunks} chunks).`
      );
      await onDocumentsChanged();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to ingest seed runbooks.");
    } finally {
      setBusy(false);
    }
  }

  async function handleMarkdownSubmit(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    setStatusMessage(null);
    try {
      const result = await ingestMarkdown(sourceFile.trim(), markdownContent);
      setStatusMessage(
        `${result.sourceFile}: ${result.status} (${result.chunkCount} chunks, ${result.embeddingDimensions}-dim embeddings).`
      );
      setSourceFile("");
      setMarkdownContent("");
      await onDocumentsChanged();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to ingest Markdown runbook.");
    } finally {
      setBusy(false);
    }
  }

  async function handlePdfSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (!pdfFile) {
      setError("Please select a .pdf file to upload.");
      return;
    }

    setBusy(true);
    setError(null);
    setStatusMessage(null);
    try {
      const result = await ingestPdf(pdfFile, {
        title: pdfTitle,
        channel: pdfChannel,
        institutionType: pdfInstitution,
        errorCode: pdfErrorCode,
        documentType: pdfDocType,
      });
      setStatusMessage(
        `${result.sourceFile}: ${result.status} (${result.chunkCount} chunks, ${result.embeddingDimensions}-dim embeddings).`
      );
      setPdfFile(null);
      setPdfTitle("");
      setPdfChannel("");
      setPdfInstitution("");
      setPdfErrorCode("");
      await onDocumentsChanged();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to ingest PDF runbook.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-slate-950/80 p-4 backdrop-blur-sm"
      role="dialog"
      aria-modal="true"
      aria-labelledby="ingest-modal-title"
    >
      <div className="flex max-h-[88vh] w-full max-w-3xl flex-col overflow-hidden rounded-2xl border border-slate-700 bg-slate-900 shadow-2xl">
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4">
          <div>
            <h2 id="ingest-modal-title" className="text-base font-semibold text-slate-100">
              Manage Runbooks &amp; Ingestion
            </h2>
            <p className="text-xs text-slate-400">
              SHA-256 content-hashed ingestion into the configured vector store
            </p>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-lg border border-slate-700 px-2.5 py-1 text-xs text-slate-300 transition hover:bg-slate-800 hover:text-white"
          >
            Close
          </button>
        </div>

        <div className="flex gap-2 border-b border-slate-800 bg-slate-950/50 px-5 py-2.5">
          {(
            [
              { id: "seed", label: `Indexed & Seed (${documents.length})` },
              { id: "markdown", label: "Paste Markdown" },
              { id: "pdf", label: "Upload PDF" },
            ] as const
          ).map((item) => (
            <button
              key={item.id}
              type="button"
              onClick={() => {
                setTab(item.id);
                setError(null);
              }}
              className={`rounded-lg px-3 py-1.5 text-xs font-medium transition ${
                tab === item.id
                  ? "bg-emerald-500/20 text-emerald-300 ring-1 ring-emerald-500/40"
                  : "text-slate-400 hover:bg-slate-800 hover:text-slate-200"
              }`}
            >
              {item.label}
            </button>
          ))}
        </div>

        <div className="flex-1 overflow-y-auto p-5">
          {error && (
            <div className="mb-4 rounded-lg border border-rose-500/40 bg-rose-500/10 px-3 py-2 text-xs text-rose-200">
              {error}
            </div>
          )}

          {statusMessage && (
            <div className="mb-4 rounded-lg border border-emerald-500/40 bg-emerald-500/10 px-3 py-2 text-xs text-emerald-200">
              {statusMessage}
            </div>
          )}

          {tab === "seed" && (
            <div className="space-y-4">
              <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-slate-800 bg-slate-950/70 p-4">
                <div>
                  <h3 className="text-sm font-medium text-slate-100">
                    Built-in Banking Runbooks
                  </h3>
                  <p className="text-xs text-slate-400">
                    Idempotently loads the 5 NIP, POS ISO-8583, MobileBanking, and EOD SQL runbooks.
                  </p>
                </div>
                <button
                  type="button"
                  onClick={handleSeed}
                  disabled={busy}
                  className="rounded-lg bg-emerald-500 px-4 py-2 text-xs font-semibold text-slate-950 transition hover:bg-emerald-400 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  {busy ? "Seeding..." : "Seed 5 Banking Runbooks"}
                </button>
              </div>

              {seedSummary && (
                <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
                  <div className="rounded-lg border border-slate-800 bg-slate-950/60 p-2.5 text-center">
                    <div className="font-mono text-base font-bold text-emerald-300">
                      {seedSummary.ingested}
                    </div>
                    <div className="text-[11px] text-slate-400">Ingested</div>
                  </div>
                  <div className="rounded-lg border border-slate-800 bg-slate-950/60 p-2.5 text-center">
                    <div className="font-mono text-base font-bold text-cyan-300">
                      {seedSummary.updated}
                    </div>
                    <div className="text-[11px] text-slate-400">Updated</div>
                  </div>
                  <div className="rounded-lg border border-slate-800 bg-slate-950/60 p-2.5 text-center">
                    <div className="font-mono text-base font-bold text-slate-200">
                      {seedSummary.unchanged}
                    </div>
                    <div className="text-[11px] text-slate-400">Unchanged</div>
                  </div>
                  <div className="rounded-lg border border-slate-800 bg-slate-950/60 p-2.5 text-center">
                    <div className="font-mono text-base font-bold text-slate-100">
                      {seedSummary.totalChunks}
                    </div>
                    <div className="text-[11px] text-slate-400">Total Chunks</div>
                  </div>
                </div>
              )}

              <div>
                <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-slate-400">
                  Indexed Documents ({documents.length})
                </h3>
                {documents.length === 0 ? (
                  <div className="rounded-lg border border-dashed border-slate-700 p-6 text-center text-xs text-slate-400">
                    No runbooks are indexed yet. Click &quot;Seed 5 Banking Runbooks&quot; above to get started.
                  </div>
                ) : (
                  <div className="overflow-x-auto rounded-lg border border-slate-800">
                    <table className="w-full text-left text-xs">
                      <thead className="bg-slate-950/80 text-[11px] uppercase tracking-wider text-slate-400">
                        <tr>
                          <th className="px-3 py-2">Source</th>
                          <th className="px-3 py-2">Channel</th>
                          <th className="px-3 py-2">Error Code</th>
                          <th className="px-3 py-2 text-right">Chunks</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-slate-800 bg-slate-900/50">
                        {documents.map((doc) => (
                          <tr key={doc.documentId}>
                            <td className="px-3 py-2">
                              <div className="font-medium text-slate-100">
                                {doc.metadata.title}
                              </div>
                              <div className="font-mono text-[10px] text-slate-400">
                                {doc.sourceFile}
                              </div>
                            </td>
                            <td className="px-3 py-2 font-mono text-[11px] text-cyan-200">
                              {doc.metadata.channel}
                            </td>
                            <td className="px-3 py-2 font-mono text-[11px] text-amber-200">
                              {doc.metadata.errorCode}
                            </td>
                            <td className="px-3 py-2 text-right font-mono text-slate-200">
                              {doc.chunkCount}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>
            </div>
          )}

          {tab === "markdown" && (
            <form onSubmit={handleMarkdownSubmit} className="space-y-4">
              <div>
                <label className="mb-1 block text-xs font-medium text-slate-300">
                  Source Filename
                </label>
                <input
                  type="text"
                  required
                  value={sourceFile}
                  onChange={(e) => setSourceFile(e.target.value)}
                  placeholder="atm-dispense-error-reconciliation.md"
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 font-mono text-xs text-slate-100 placeholder:text-slate-500 focus:border-emerald-400 focus:outline-none"
                />
              </div>

              <div>
                <label className="mb-1 block text-xs font-medium text-slate-300">
                  Markdown Content (YAML frontmatter optional)
                </label>
                <textarea
                  required
                  rows={11}
                  value={markdownContent}
                  onChange={(e) => setMarkdownContent(e.target.value)}
                  placeholder={MARKDOWN_PLACEHOLDER}
                  className="w-full rounded-lg border border-slate-700 bg-slate-950 p-3 font-mono text-xs text-slate-100 placeholder:text-slate-500 focus:border-emerald-400 focus:outline-none"
                />
              </div>

              <div className="flex justify-end">
                <button
                  type="submit"
                  disabled={busy}
                  className="rounded-lg bg-emerald-500 px-4 py-2 text-xs font-semibold text-slate-950 transition hover:bg-emerald-400 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  {busy ? "Ingesting..." : "Ingest Markdown Runbook"}
                </button>
              </div>
            </form>
          )}

          {tab === "pdf" && (
            <form onSubmit={handlePdfSubmit} className="space-y-4">
              <div>
                <label className="mb-1 block text-xs font-medium text-slate-300">
                  PDF File (max 10 MB)
                </label>
                <input
                  type="file"
                  accept=".pdf,application/pdf"
                  onChange={(e) => setPdfFile(e.target.files?.[0] ?? null)}
                  className="block w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-xs text-slate-300 file:mr-3 file:rounded file:border-0 file:bg-slate-800 file:px-3 file:py-1 file:text-xs file:font-medium file:text-emerald-300 hover:file:bg-slate-700"
                />
              </div>

              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                <div>
                  <label className="mb-1 block text-xs text-slate-400">Title (optional)</label>
                  <input
                    type="text"
                    value={pdfTitle}
                    onChange={(e) => setPdfTitle(e.target.value)}
                    placeholder="Derived from filename if blank"
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-xs text-slate-100 placeholder:text-slate-500 focus:border-emerald-400 focus:outline-none"
                  />
                </div>
                <div>
                  <label className="mb-1 block text-xs text-slate-400">Channel (optional)</label>
                  <input
                    type="text"
                    value={pdfChannel}
                    onChange={(e) => setPdfChannel(e.target.value)}
                    placeholder="NIP-Outward"
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-xs text-slate-100 placeholder:text-slate-500 focus:border-emerald-400 focus:outline-none"
                  />
                </div>
                <div>
                  <label className="mb-1 block text-xs text-slate-400">
                    Institution Type (optional)
                  </label>
                  <input
                    type="text"
                    value={pdfInstitution}
                    onChange={(e) => setPdfInstitution(e.target.value)}
                    placeholder="CommercialBank"
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-xs text-slate-100 placeholder:text-slate-500 focus:border-emerald-400 focus:outline-none"
                  />
                </div>
                <div>
                  <label className="mb-1 block text-xs text-slate-400">
                    Error Code (optional)
                  </label>
                  <input
                    type="text"
                    value={pdfErrorCode}
                    onChange={(e) => setPdfErrorCode(e.target.value)}
                    placeholder="HTTP-504"
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-xs text-slate-100 placeholder:text-slate-500 focus:border-emerald-400 focus:outline-none"
                  />
                </div>
                <div>
                  <label className="mb-1 block text-xs text-slate-400">Document Type</label>
                  <select
                    value={pdfDocType}
                    onChange={(e) => setPdfDocType(e.target.value)}
                    className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-xs text-slate-100 focus:border-emerald-400 focus:outline-none"
                  >
                    <option value="Runbook">Runbook</option>
                    <option value="Postmortem">Postmortem</option>
                    <option value="SQL-Playbook">SQL-Playbook</option>
                    <option value="SchemeSpec">SchemeSpec</option>
                  </select>
                </div>
              </div>

              <div className="flex justify-end">
                <button
                  type="submit"
                  disabled={busy}
                  className="rounded-lg bg-emerald-500 px-4 py-2 text-xs font-semibold text-slate-950 transition hover:bg-emerald-400 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  {busy ? "Uploading..." : "Upload & Ingest PDF"}
                </button>
              </div>
            </form>
          )}
        </div>
      </div>
    </div>
  );
}
