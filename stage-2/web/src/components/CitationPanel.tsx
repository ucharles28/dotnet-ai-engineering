"use client";

import React, { useEffect, useRef } from "react";
import type { CitationItem, CitationVerificationReport } from "@/lib/api";

interface CitationPanelProps {
  citations: CitationItem[];
  retrievalMs: number | null;
  activeCitationIndex: number | null;
  onSelectCitation: (index: number) => void;
  verification: CitationVerificationReport | null;
}

function formatScore(value: number | null, digits = 3): string {
  if (value === null || Number.isNaN(value)) return "—";
  return value.toFixed(digits);
}

export function CitationPanel({
  citations,
  retrievalMs,
  activeCitationIndex,
  onSelectCitation,
  verification,
}: CitationPanelProps) {
  const cardRefs = useRef<Record<number, HTMLDivElement | null>>({});
  const validSet = new Set(verification?.validCitedIndices ?? []);

  useEffect(() => {
    if (activeCitationIndex === null) return;
    const node = cardRefs.current[activeCitationIndex];
    if (node) {
      node.scrollIntoView({ behavior: "smooth", block: "nearest" });
    }
  }, [activeCitationIndex]);

  return (
    <aside className="flex flex-col rounded-xl border border-slate-800 bg-slate-900/70">
      <div className="flex items-center justify-between border-b border-slate-800 px-4 py-3">
        <div>
          <h2 className="text-sm font-semibold text-slate-100">
            Citations &amp; Evidence
          </h2>
          <p className="text-xs text-slate-400">
            {citations.length > 0
              ? `${citations.length} retrieved excerpt${citations.length === 1 ? "" : "s"}${
                  retrievalMs !== null ? ` in ${retrievalMs}ms` : ""
                }`
              : "Sources appear here as retrieval completes"}
          </p>
        </div>
        {citations.length > 0 && (
          <span className="rounded-md border border-slate-700 bg-slate-950 px-2 py-0.5 font-mono text-[11px] text-cyan-300">
            {citations.length} src
          </span>
        )}
      </div>

      <div className="flex max-h-[68vh] flex-col gap-3 overflow-y-auto p-3">
        {citations.length === 0 ? (
          <div className="rounded-lg border border-dashed border-slate-700/80 bg-slate-950/40 px-4 py-8 text-center text-xs text-slate-400">
            Submit a banking ops question to inspect ranked runbook chunks,
            metadata tags, and RRF scores.
          </div>
        ) : (
          citations.map((citation) => {
            const isActive = activeCitationIndex === citation.index;
            const isVerifiedCited = validSet.has(citation.index);

            return (
              <div
                key={citation.chunkId}
                ref={(el) => {
                  cardRefs.current[citation.index] = el;
                }}
                onClick={() => onSelectCitation(citation.index)}
                className={`cursor-pointer rounded-lg border p-3 transition ${
                  isActive
                    ? "border-emerald-400/90 bg-emerald-500/10 shadow-sm shadow-emerald-950"
                    : "border-slate-800 bg-slate-950/60 hover:border-slate-600"
                }`}
              >
                <div className="flex items-start justify-between gap-2">
                  <div className="flex items-center gap-2">
                    <span
                      className={`inline-flex h-6 min-w-6 items-center justify-center rounded px-1.5 font-mono text-xs font-bold ${
                        isActive
                          ? "bg-emerald-400 text-slate-950"
                          : "bg-cyan-500/20 text-cyan-300"
                      }`}
                    >
                      [{citation.index}]
                    </span>
                    <div className="min-w-0">
                      <p className="truncate font-mono text-[11px] text-slate-300">
                        {citation.sourceFile}
                      </p>
                      <p className="truncate text-xs font-medium text-slate-100">
                        {citation.sectionTitle}
                      </p>
                    </div>
                  </div>
                  {isVerifiedCited && (
                    <span className="shrink-0 rounded-full border border-emerald-500/40 bg-emerald-500/15 px-2 py-0.5 text-[10px] font-medium text-emerald-300">
                      Cited
                    </span>
                  )}
                </div>

                <p className="mt-1.5 text-[11px] text-slate-400">
                  {citation.title}
                </p>

                <div className="mt-2 flex flex-wrap gap-1.5">
                  <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[10px] text-cyan-200">
                    {citation.metadata.channel}
                  </span>
                  <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[10px] text-amber-200">
                    {citation.metadata.errorCode}
                  </span>
                  <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[10px] text-slate-300">
                    {citation.metadata.institutionType}
                  </span>
                  <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[10px] text-slate-400">
                    {citation.metadata.documentType}
                  </span>
                </div>

                <div className="mt-2 flex flex-wrap gap-x-3 gap-y-1 border-t border-slate-800/80 pt-2 font-mono text-[10px] text-slate-400">
                  <span>
                    RRF{" "}
                    <span className="text-emerald-300">
                      {formatScore(citation.fusedScore, 4)}
                    </span>
                  </span>
                  <span>
                    Sem{" "}
                    <span className="text-slate-200">
                      {formatScore(citation.semanticScore, 3)}
                    </span>
                  </span>
                  <span>
                    KW{" "}
                    <span className="text-slate-200">
                      {formatScore(citation.keywordScore, 3)}
                    </span>
                  </span>
                </div>

                <pre className="mt-2 max-h-40 overflow-y-auto whitespace-pre-wrap rounded border border-slate-800/80 bg-slate-950 p-2 font-sans text-[11px] leading-relaxed text-slate-300">
                  {citation.excerpt}
                </pre>
              </div>
            );
          })
        )}
      </div>
    </aside>
  );
}
