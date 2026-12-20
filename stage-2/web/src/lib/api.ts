export const API_BASE_URL = (
  process.env.NEXT_PUBLIC_API_BASE_URL || "http://localhost:5202"
).replace(/\/+$/, "");

export type SearchMode = "Hybrid" | "Semantic" | "Keyword";

export interface HealthResponse {
  status: string;
  provider: string;
  chatModelId: string;
  fallbackChatModelId: string | null;
  embeddingModelId: string;
  embeddingDimensions: number;
  storageBackend: string;
  documentCount: number;
  chunkCount: number;
  timestampUtc: string;
}

export interface RunbookMetadata {
  title: string;
  institutionType: string;
  channel: string;
  errorCode: string;
  documentType: string;
}

export interface RunbookDocumentRecord {
  documentId: string;
  sourceFile: string;
  contentHash: string;
  metadata: RunbookMetadata;
  chunkCount: number;
  ingestedAtUtc: string;
}

export interface IngestDocumentResult {
  documentId: string;
  sourceFile: string;
  status: string;
  chunkCount: number;
  embeddingDimensions: number;
  contentHash: string;
}

export interface SeedIngestionSummary {
  totalFiles: number;
  ingested: number;
  updated: number;
  unchanged: number;
  totalChunks: number;
  results: IngestDocumentResult[];
}

export interface SearchFilter {
  channel?: string | null;
  errorCode?: string | null;
  institutionType?: string | null;
  documentType?: string | null;
}

export interface HybridSearchRequest {
  query: string;
  topK: number;
  mode: SearchMode;
  filter?: SearchFilter | null;
}

export interface SearchHit {
  chunkId: string;
  documentId: string;
  sourceFile: string;
  title: string;
  sectionTitle: string;
  content: string;
  metadata: RunbookMetadata;
  semanticScore: number | null;
  keywordScore: number | null;
  fusedScore: number;
  semanticRank: number | null;
  keywordRank: number | null;
}

export interface HybridSearchResponse {
  query: string;
  mode: string;
  storageBackend: string;
  filter: SearchFilter | null;
  totalHits: number;
  elapsedMs: number;
  hits: SearchHit[];
}

export interface AskRunbookRequest {
  question: string;
  topK: number;
  mode: SearchMode;
  filter?: SearchFilter | null;
}

export interface CitationItem {
  index: number;
  chunkId: string;
  documentId: string;
  sourceFile: string;
  title: string;
  sectionTitle: string;
  excerpt: string;
  metadata: RunbookMetadata;
  fusedScore: number;
  semanticScore: number | null;
  keywordScore: number | null;
}

export interface CitationVerificationReport {
  isGrounded: boolean;
  validCitedIndices: number[];
  invalidCitedIndices: number[];
  warnings: string[];
}

export interface AskMetadata {
  provider: string;
  modelId: string;
  searchMode: string;
  storageBackend: string;
  retrievedChunks: number;
  retrievalMs: number;
  generationMs: number;
  totalMs: number;
  inputTokens: number | null;
  outputTokens: number | null;
}

export interface AskStreamSourcesEvent {
  citations: CitationItem[];
  retrievalMs: number;
}

export interface AskStreamTokenEvent {
  delta: string;
  sequence: number;
}

export interface AskStreamCompletedEvent {
  insufficientEvidence: boolean;
  verification: CitationVerificationReport;
  metadata: AskMetadata;
}

export interface AskStreamHandlers {
  onSources?: (event: AskStreamSourcesEvent) => void;
  onToken?: (event: AskStreamTokenEvent) => void;
  onCompleted?: (event: AskStreamCompletedEvent) => void;
}

interface ProblemDetailsPayload {
  title?: string;
  detail?: string;
  message?: string;
  errors?: Record<string, string[]>;
}

async function extractErrorMessage(response: Response): Promise<string> {
  const fallback = `HTTP ${response.status} ${response.statusText}`.trim();
  const contentType = response.headers.get("content-type") ?? "";

  try {
    if (contentType.includes("json")) {
      const payload = (await response.json()) as ProblemDetailsPayload;
      if (payload.errors) {
        const messages = Object.values(payload.errors).flat().filter(Boolean);
        if (messages.length > 0) {
          return messages.join(" ");
        }
      }

      if (payload.detail) return payload.detail;
      if (payload.message) return payload.message;
      if (payload.title) return payload.title;
    } else {
      const text = (await response.text()).trim();
      if (text) return text;
    }
  } catch {
    // Fall back to HTTP status text when the error body cannot be parsed.
  }

  return fallback;
}

export async function getHealth(signal?: AbortSignal): Promise<HealthResponse> {
  const response = await fetch(`${API_BASE_URL}/health`, {
    method: "GET",
    cache: "no-store",
    signal,
  });

  if (!response.ok) {
    throw new Error(await extractErrorMessage(response));
  }

  return (await response.json()) as HealthResponse;
}

export async function listDocuments(
  signal?: AbortSignal
): Promise<RunbookDocumentRecord[]> {
  const response = await fetch(`${API_BASE_URL}/api/documents`, {
    method: "GET",
    cache: "no-store",
    signal,
  });

  if (!response.ok) {
    throw new Error(await extractErrorMessage(response));
  }

  return (await response.json()) as RunbookDocumentRecord[];
}

export async function ingestSeedRunbooks(): Promise<SeedIngestionSummary> {
  const response = await fetch(`${API_BASE_URL}/api/documents/ingest-seed`, {
    method: "POST",
  });

  if (!response.ok) {
    throw new Error(await extractErrorMessage(response));
  }

  return (await response.json()) as SeedIngestionSummary;
}

export async function ingestMarkdown(
  sourceFile: string,
  markdownContent: string,
  metadata?: RunbookMetadata | null
): Promise<IngestDocumentResult> {
  const response = await fetch(`${API_BASE_URL}/api/documents/ingest`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({
      sourceFile,
      markdownContent,
      metadata: metadata ?? undefined,
    }),
  });

  if (!response.ok) {
    throw new Error(await extractErrorMessage(response));
  }

  return (await response.json()) as IngestDocumentResult;
}

export interface PdfMetadataOverrides {
  title?: string;
  institutionType?: string;
  channel?: string;
  errorCode?: string;
  documentType?: string;
}

export async function ingestPdf(
  file: File,
  overrides?: PdfMetadataOverrides
): Promise<IngestDocumentResult> {
  const formData = new FormData();
  formData.append("file", file);

  if (overrides?.title?.trim()) formData.append("title", overrides.title.trim());
  if (overrides?.institutionType?.trim()) {
    formData.append("institutionType", overrides.institutionType.trim());
  }
  if (overrides?.channel?.trim()) {
    formData.append("channel", overrides.channel.trim());
  }
  if (overrides?.errorCode?.trim()) {
    formData.append("errorCode", overrides.errorCode.trim());
  }
  if (overrides?.documentType?.trim()) {
    formData.append("documentType", overrides.documentType.trim());
  }

  const response = await fetch(`${API_BASE_URL}/api/documents/ingest-pdf`, {
    method: "POST",
    body: formData,
  });

  if (!response.ok) {
    throw new Error(await extractErrorMessage(response));
  }

  return (await response.json()) as IngestDocumentResult;
}

export async function searchRunbooks(
  request: HybridSearchRequest,
  signal?: AbortSignal
): Promise<HybridSearchResponse> {
  const response = await fetch(`${API_BASE_URL}/api/search`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(request),
    signal,
  });

  if (!response.ok) {
    throw new Error(await extractErrorMessage(response));
  }

  return (await response.json()) as HybridSearchResponse;
}

function dispatchSseFrame(rawFrame: string, handlers: AskStreamHandlers): void {
  let eventName = "message";
  const dataLines: string[] = [];

  for (const line of rawFrame.split("\n")) {
    if (!line || line.startsWith(":")) {
      continue;
    }

    const colonIndex = line.indexOf(":");
    const field = colonIndex === -1 ? line : line.slice(0, colonIndex);
    let value = colonIndex === -1 ? "" : line.slice(colonIndex + 1);
    if (value.startsWith(" ")) {
      value = value.slice(1);
    }

    if (field === "event") {
      eventName = value.trim();
    } else if (field === "data") {
      dataLines.push(value);
    }
  }

  if (dataLines.length === 0) {
    return;
  }

  const rawData = dataLines.join("\n");
  if (eventName === "sources") {
    handlers.onSources?.(JSON.parse(rawData) as AskStreamSourcesEvent);
  } else if (eventName === "token") {
    handlers.onToken?.(JSON.parse(rawData) as AskStreamTokenEvent);
  } else if (eventName === "completed") {
    handlers.onCompleted?.(JSON.parse(rawData) as AskStreamCompletedEvent);
  }
}

export async function askRunbooksStream(
  request: AskRunbookRequest,
  handlers: AskStreamHandlers,
  signal?: AbortSignal
): Promise<void> {
  const response = await fetch(`${API_BASE_URL}/api/ask/stream`, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      Accept: "text/event-stream",
    },
    body: JSON.stringify(request),
    signal,
  });

  if (!response.ok) {
    throw new Error(await extractErrorMessage(response));
  }

  if (!response.body) {
    throw new Error("Streaming response body is unavailable in this browser.");
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder("utf-8");
  let buffer = "";

  try {
    while (true) {
      const { value, done } = await reader.read();
      if (done) {
        break;
      }

      buffer += decoder.decode(value, { stream: true }).replace(/\r\n/g, "\n");

      let separatorIndex = buffer.indexOf("\n\n");
      while (separatorIndex !== -1) {
        const frame = buffer.slice(0, separatorIndex);
        buffer = buffer.slice(separatorIndex + 2);
        if (frame.trim().length > 0) {
          dispatchSseFrame(frame, handlers);
        }
        separatorIndex = buffer.indexOf("\n\n");
      }
    }

    buffer += decoder.decode().replace(/\r\n/g, "\n");
    if (buffer.trim().length > 0) {
      dispatchSseFrame(buffer, handlers);
    }
  } finally {
    reader.releaseLock();
  }
}
