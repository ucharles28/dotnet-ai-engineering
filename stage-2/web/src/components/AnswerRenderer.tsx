"use client";

import React, { useState } from "react";
import type {
  AskMetadata,
  CitationVerificationReport,
} from "@/lib/api";

interface AnswerRendererProps {
  answer: string;
  isStreaming: boolean;
  insufficientEvidence: boolean;
  verification: CitationVerificationReport | null;
  metadata: AskMetadata | null;
  activeCitationIndex: number | null;
  onSelectCitation: (index: number) => void;
  totalCitations: number;
}

type Block =
  | { type: "code"; language: string; content: string }
  | { type: "heading"; level: number; text: string }
  | { type: "ul"; items: string[] }
  | { type: "ol"; items: string[] }
  | { type: "paragraph"; text: string };

function parseBlocks(markdown: string): Block[] {
  const lines = markdown.replace(/\r\n/g, "\n").split("\n");
  const blocks: Block[] = [];
  let i = 0;

  while (i < lines.length) {
    const line = lines[i];

    if (line.trimStart().startsWith("```")) {
      const language = line.trimStart().slice(3).trim();
      const codeLines: string[] = [];
      i++;
      while (i < lines.length && !lines[i].trimStart().startsWith("```")) {
        codeLines.push(lines[i]);
        i++;
      }
      if (i < lines.length) i++;
      blocks.push({ type: "code", language, content: codeLines.join("\n") });
      continue;
    }

    if (line.trim().length === 0) {
      i++;
      continue;
    }

    const headingMatch = /^(#{1,4})\s+(.+)$/.exec(line.trim());
    if (headingMatch) {
      blocks.push({
        type: "heading",
        level: headingMatch[1].length,
        text: headingMatch[2],
      });
      i++;
      continue;
    }

    if (/^[-*]\s+/.test(line.trim())) {
      const items: string[] = [];
      while (i < lines.length && /^[-*]\s+/.test(lines[i].trim())) {
        items.push(lines[i].trim().replace(/^[-*]\s+/, ""));
        i++;
      }
      blocks.push({ type: "ul", items });
      continue;
    }

    if (/^\d+\.\s+/.test(line.trim())) {
      const items: string[] = [];
      while (i < lines.length && /^\d+\.\s+/.test(lines[i].trim())) {
        items.push(lines[i].trim().replace(/^\d+\.\s+/, ""));
        i++;
      }
      blocks.push({ type: "ol", items });
      continue;
    }

    const paragraphLines: string[] = [];
    while (
      i < lines.length &&
      lines[i].trim().length > 0 &&
      !lines[i].trimStart().startsWith("```") &&
      !/^(#{1,4})\s+/.test(lines[i].trim()) &&
      !/^[-*]\s+/.test(lines[i].trim()) &&
      !/^\d+\.\s+/.test(lines[i].trim())
    ) {
      paragraphLines.push(lines[i]);
      i++;
    }
    blocks.push({ type: "paragraph", text: paragraphLines.join(" ") });
  }

  return blocks;
}

function CodeBlock({ language, content }: { language: string; content: string }) {
  const [copied, setCopied] = useState(false);

  async function handleCopy() {
    try {
      await navigator.clipboard.writeText(content);
      setCopied(true);
      setTimeout(() => setCopied(false), 1500);
    } catch {
      // Clipboard API may be unavailable in insecure contexts.
    }
  }

  return (
    <div className="my-3 overflow-hidden rounded-lg border border-slate-700/80 bg-slate-950">
      <div className="flex items-center justify-between border-b border-slate-800 bg-slate-900/90 px-3 py-1.5 text-xs">
        <span className="font-mono uppercase tracking-wider text-slate-400">
          {language || "text"}
        </span>
        <button
          type="button"
          onClick={handleCopy}
          className="rounded px-2 py-0.5 text-xs font-medium text-slate-300 transition hover:bg-slate-800 hover:text-emerald-300"
        >
          {copied ? "Copied" : "Copy"}
        </button>
      </div>
      <pre className="overflow-x-auto p-3 font-mono text-xs leading-relaxed text-emerald-100">
        <code>{content}</code>
      </pre>
    </div>
  );
}

export function AnswerRenderer({
  answer,
  isStreaming,
  insufficientEvidence,
  verification,
  metadata,
  activeCitationIndex,
  onSelectCitation,
  totalCitations,
}: AnswerRendererProps) {
  const invalidSet = new Set(verification?.invalidCitedIndices ?? []);

  function renderCitationsAndPlain(segment: string, keyPrefix: string): React.ReactNode[] {
    const nodes: React.ReactNode[] = [];
    const regex = /\[(\d+(?:\s*,\s*\d+)*)\]/g;
    let lastIndex = 0;
    let match: RegExpExecArray | null;

    while ((match = regex.exec(segment)) !== null) {
      const matchIndex = match.index;
      if (matchIndex > lastIndex) {
        nodes.push(segment.slice(lastIndex, matchIndex));
      }

      const rawIndices = match[1]
        .split(",")
        .map((part) => Number.parseInt(part.trim(), 10))
        .filter((num) => !Number.isNaN(num));

      nodes.push(
        <span key={`${keyPrefix}-cite-${matchIndex}`} className="mx-0.5 inline-flex items-center gap-0.5 align-baseline">
          {rawIndices.map((idx) => {
            const isOutOfRange =
              invalidSet.has(idx) || (totalCitations > 0 && (idx < 1 || idx > totalCitations));
            const isActive = activeCitationIndex === idx;

            return (
              <button
                key={`${keyPrefix}-idx-${matchIndex}-${idx}`}
                type="button"
                onClick={() => onSelectCitation(idx)}
                disabled={isOutOfRange}
                title={
                  isOutOfRange
                    ? `Out-of-range citation [${idx}]`
                    : `Inspect source [${idx}]`
                }
                className={`inline-flex h-5 min-w-5 items-center justify-center rounded px-1 font-mono text-[11px] font-semibold transition ${
                  isOutOfRange
                    ? "cursor-not-allowed border border-amber-500/60 bg-amber-500/15 text-amber-300"
                    : isActive
                      ? "border border-emerald-400 bg-emerald-400 text-slate-950 shadow-sm"
                      : "border border-cyan-500/40 bg-cyan-500/15 text-cyan-200 hover:border-cyan-400 hover:bg-cyan-500/25"
                }`}
              >
                {idx}
              </button>
            );
          })}
        </span>
      );

      lastIndex = regex.lastIndex;
    }

    if (lastIndex < segment.length) {
      nodes.push(segment.slice(lastIndex));
    }

    return nodes;
  }

  function renderInline(text: string, keyPrefix: string): React.ReactNode[] {
    const tokens = text.split(/(\*\*[^*]+\*\*|`[^`]+`)/g);
    return tokens.flatMap((token, idx) => {
      const key = `${keyPrefix}-${idx}`;
      if (token.startsWith("**") && token.endsWith("**") && token.length > 4) {
        return (
          <strong key={key} className="font-semibold text-slate-50">
            {renderCitationsAndPlain(token.slice(2, -2), `${key}-b`)}
          </strong>
        );
      }

      if (token.startsWith("`") && token.endsWith("`") && token.length > 2) {
        return (
          <code
            key={key}
            className="rounded border border-slate-700/80 bg-slate-800/90 px-1.5 py-0.5 font-mono text-[12px] text-emerald-300"
          >
            {token.slice(1, -1)}
          </code>
        );
      }

      return renderCitationsAndPlain(token, key);
    });
  }

  const blocks = parseBlocks(answer);

  return (
    <div className="flex flex-col gap-4">
      {(verification || insufficientEvidence) && (
        <div className="flex flex-col gap-2">
          <div className="flex flex-wrap items-center gap-2">
            {insufficientEvidence ? (
              <span className="inline-flex items-center gap-1.5 rounded-full border border-slate-600 bg-slate-800/90 px-3 py-1 text-xs font-medium text-slate-200">
                <span className="h-2 w-2 rounded-full bg-amber-400" />
                Insufficient Runbook Evidence
              </span>
            ) : verification?.isGrounded ? (
              <span className="inline-flex items-center gap-1.5 rounded-full border border-emerald-500/40 bg-emerald-500/15 px-3 py-1 text-xs font-medium text-emerald-300">
                <span className="h-2 w-2 rounded-full bg-emerald-400" />
                Verified Grounded
              </span>
            ) : (
              <span className="inline-flex items-center gap-1.5 rounded-full border border-amber-500/40 bg-amber-500/15 px-3 py-1 text-xs font-medium text-amber-200">
                <span className="h-2 w-2 rounded-full bg-amber-400" />
                Citation Warning
              </span>
            )}

            {verification && verification.validCitedIndices.length > 0 && (
              <span className="text-xs text-slate-400">
                Valid citations:{" "}
                <span className="font-mono text-slate-200">
                  {verification.validCitedIndices.map((i) => `[${i}]`).join(" ")}
                </span>
              </span>
            )}
          </div>

          {verification && verification.warnings.length > 0 && (
            <div className="rounded-lg border border-amber-500/35 bg-amber-500/10 px-3 py-2 text-xs text-amber-200">
              {verification.warnings.map((warning, idx) => (
                <p key={idx}>{warning}</p>
              ))}
            </div>
          )}
        </div>
      )}

      <div className="space-y-3 text-sm leading-relaxed text-slate-200">
        {blocks.map((block, idx) => {
          if (block.type === "code") {
            return (
              <CodeBlock
                key={`code-${idx}`}
                language={block.language}
                content={block.content}
              />
            );
          }

          if (block.type === "heading") {
            return (
              <h3
                key={`h-${idx}`}
                className="pt-2 text-sm font-semibold tracking-wide text-emerald-300"
              >
                {renderInline(block.text, `h-${idx}`)}
              </h3>
            );
          }

          if (block.type === "ul") {
            return (
              <ul key={`ul-${idx}`} className="list-disc space-y-1.5 pl-5 marker:text-emerald-400">
                {block.items.map((item, itemIdx) => (
                  <li key={`ul-${idx}-${itemIdx}`}>
                    {renderInline(item, `ul-${idx}-${itemIdx}`)}
                  </li>
                ))}
              </ul>
            );
          }

          if (block.type === "ol") {
            return (
              <ol key={`ol-${idx}`} className="list-decimal space-y-1.5 pl-5 marker:font-mono marker:text-emerald-400">
                {block.items.map((item, itemIdx) => (
                  <li key={`ol-${idx}-${itemIdx}`}>
                    {renderInline(item, `ol-${idx}-${itemIdx}`)}
                  </li>
                ))}
              </ol>
            );
          }

          return (
            <p key={`p-${idx}`} className="whitespace-pre-wrap">
              {renderInline(block.text, `p-${idx}`)}
            </p>
          );
        })}

        {isStreaming && (
          <span
            aria-label="Streaming response"
            className="inline-block h-4 w-2 animate-pulse rounded-sm bg-emerald-400 align-middle"
          />
        )}
      </div>

      {metadata && (
        <div className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-1.5 rounded-lg border border-slate-800 bg-slate-950/70 px-3 py-2 font-mono text-[11px] text-slate-400">
          <span>
            <span className="text-slate-500">model:</span>{" "}
            <span className="text-slate-200">
              {metadata.provider}/{metadata.modelId}
            </span>
          </span>
          <span>
            <span className="text-slate-500">mode:</span>{" "}
            <span className="text-cyan-300">{metadata.searchMode}</span>
          </span>
          <span>
            <span className="text-slate-500">store:</span>{" "}
            <span className="text-slate-200">{metadata.storageBackend}</span>
          </span>
          <span>
            <span className="text-slate-500">chunks:</span>{" "}
            <span className="text-slate-200">{metadata.retrievedChunks}</span>
          </span>
          <span>
            <span className="text-slate-500">retrieval:</span>{" "}
            <span className="text-slate-200">{metadata.retrievalMs}ms</span>
          </span>
          <span>
            <span className="text-slate-500">gen:</span>{" "}
            <span className="text-slate-200">{metadata.generationMs}ms</span>
          </span>
          <span>
            <span className="text-slate-500">total:</span>{" "}
            <span className="text-emerald-300">{metadata.totalMs}ms</span>
          </span>
          {(metadata.inputTokens !== null || metadata.outputTokens !== null) && (
            <span>
              <span className="text-slate-500">tokens:</span>{" "}
              <span className="text-slate-200">
                {metadata.inputTokens ?? 0} in / {metadata.outputTokens ?? 0} out
              </span>
            </span>
          )}
        </div>
      )}
    </div>
  );
}
