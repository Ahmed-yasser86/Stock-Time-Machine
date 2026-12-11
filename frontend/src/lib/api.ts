import type {
  Company,
  ClusterBrief,
  CompareBriefResponse,
  CompareThreadsResponse,
  CopilotBriefResponse,
  ExplainerResponse,
  CandidatesResponse,
  HypeSignalsResponse,
  MovesJobResponse,
  LiveQuote,
  ReviewResponse,
  MethodologyDoc,
  MovesResponse,
  NarrativesResponse,
  NewsSource,
  ProblemDetails,
  SimulationRequest,
  SimulationResponse,
  SnapshotResponse,
  ThreadArticlesResponse,
} from '../types';

export const API_BASE = import.meta.env.VITE_API_URL || 'http://localhost:5251';

export class ApiError extends Error {
  status: number;
  problem: ProblemDetails | null;
  constructor(message: string, status: number, problem: ProblemDetails | null) {
    super(message);
    this.status = status;
    this.problem = problem;
  }
}

async function request<T>(path: string, options?: RequestInit): Promise<T> {
  let resp: Response;
  try {
    resp = await fetch(`${API_BASE}${path}`, {
      // The session is an httpOnly cookie; cross-origin calls must opt in.
      credentials: 'include',
      headers: { Accept: 'application/json' },
      ...options,
    });
  } catch {
    if (options?.signal?.aborted) {
      throw new ApiError('The request was cancelled.', 499, null);
    }
    throw new ApiError('The investigation service is unreachable. Check that the backend is running and try again.', 0, null);
  }

  if (!resp.ok) {
    let problem: ProblemDetails | null = null;
    try {
      problem = (await resp.json()) as ProblemDetails;
    } catch {
      /* non-JSON error body */
    }
    throw new ApiError(problem?.detail || resp.statusText || 'Request failed', resp.status, problem);
  }
  return (await resp.json()) as T;
}

export function apiErrorMessage(err: unknown, fallback: string): string {
  if (err instanceof ApiError && err.message) return err.message;
  if (err instanceof Error && err.message) return err.message;
  return fallback;
}

export const api = {
  health: () => request<{ status: string; time: string }>('/health'),
  companySearch: (q: string) =>
    request<Company[]>(`/api/timemachine/company-search?q=${encodeURIComponent(q)}`),
  snapshot: (symbol: string, date: string, newsSource?: NewsSource) =>
    request<SnapshotResponse>(
      `/api/timemachine/snapshot?symbol=${encodeURIComponent(symbol)}&date=${encodeURIComponent(date)}` +
        (newsSource ? `&newsSource=${encodeURIComponent(newsSource)}` : ''),
    ),
  quote: (symbol: string) =>
    request<LiveQuote>(`/api/timemachine/quote?symbol=${encodeURIComponent(symbol)}`),
  createMovesJob: (body: { symbol: string; date: string; newsSource?: NewsSource }) =>
    request<MovesJobResponse>('/api/timemachine/moves/jobs', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify(body),
    }),
  moves: (symbol: string, date: string, newsSource?: NewsSource, signal?: AbortSignal) =>
    request<MovesResponse>(
      `/api/timemachine/moves?symbol=${encodeURIComponent(symbol)}&date=${encodeURIComponent(date)}` +
        (newsSource ? `&newsSource=${encodeURIComponent(newsSource)}` : ''),
      { signal },
    ),
  narratives: (symbol: string, date: string, newsSource?: NewsSource) =>
    request<NarrativesResponse>(
      `/api/timemachine/narratives?symbol=${encodeURIComponent(symbol)}&date=${encodeURIComponent(date)}` +
        (newsSource ? `&newsSource=${encodeURIComponent(newsSource)}` : ''),
    ),
  hypeSignals: (symbol: string, date: string, newsSource?: NewsSource) =>
    request<HypeSignalsResponse>(
      `/api/timemachine/hype/signals?symbol=${encodeURIComponent(symbol)}&date=${encodeURIComponent(date)}` +
        (newsSource ? `&newsSource=${encodeURIComponent(newsSource)}` : ''),
    ),
  hypeBrief: (body: { symbol: string; date: string; newsSource?: NewsSource; peakDate: string; signalId: string; caseId?: string }) =>
    request<{ brief: ClusterBrief | null }>(`/api/timemachine/hype/brief`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify(body),
    }),
  threadArticles: (symbol: string, date: string, newsSource: NewsSource | undefined, ids: string[]) =>
    request<ThreadArticlesResponse>(
      `/api/timemachine/narratives/articles?symbol=${encodeURIComponent(symbol)}&date=${encodeURIComponent(date)}` +
        (newsSource ? `&newsSource=${encodeURIComponent(newsSource)}` : '') +
        `&ids=${encodeURIComponent(ids.join(','))}`,
    ),
  candidates: (symbol: string, date: string, newsSource?: NewsSource) =>
    request<CandidatesResponse>(
      `/api/timemachine/narratives/candidates?symbol=${encodeURIComponent(symbol)}&date=${encodeURIComponent(date)}` +
        (newsSource ? `&newsSource=${encodeURIComponent(newsSource)}` : ''),
    ),
  approveCandidate: (articleId: string, symbol: string) =>
    request<{ approved: boolean }>(
      `/api/timemachine/narratives/candidates/${encodeURIComponent(articleId)}/approve?symbol=${encodeURIComponent(symbol)}`,
      { method: 'POST' },
    ),
  rejectCandidate: (articleId: string, symbol: string) =>
    request<{ rejected: boolean }>(
      `/api/timemachine/narratives/candidates/${encodeURIComponent(articleId)}/reject?symbol=${encodeURIComponent(symbol)}`,
      { method: 'POST' },
    ),
  compareThreads: (symbols: string[], date: string, newsSource: NewsSource) =>
    request<CompareThreadsResponse>(
      `/api/timemachine/compare/threads?symbols=${encodeURIComponent(symbols.join(','))}&date=${encodeURIComponent(date)}` +
        `&newsSource=${encodeURIComponent(newsSource)}`,
    ),
  compareBrief: (symbols: string[], date: string, newsSource: NewsSource, terms: string[]) =>
    request<CompareBriefResponse>(
      `/api/timemachine/compare/brief?symbols=${encodeURIComponent(symbols.join(','))}&date=${encodeURIComponent(date)}` +
        `&newsSource=${encodeURIComponent(newsSource)}&terms=${encodeURIComponent(terms.join(','))}`,
    ),
  copilot: (
    action: 'filings-summary' | 'contrast' | 'explain-uncertainty' | 'gist' | 'suggest',
    body: { symbol: string; date: string; newsSource?: NewsSource; ids?: string[]; gaps?: string[] },
  ) =>
    request<CopilotBriefResponse>(`/api/timemachine/copilot/${action}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify(body),
    }),
  explain: (body: { question: string; facts?: string }) =>
    request<ExplainerResponse>('/api/timemachine/copilot/explain', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify(body),
    }),
  reviewNote: (body: { symbol: string; date: string; newsSource?: NewsSource; note: string }) =>
    request<ReviewResponse>('/api/timemachine/copilot/review', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify(body),
    }),
  methodology: () => request<MethodologyDoc>('/api/timemachine/methodology'),
  runSimulation: (body: SimulationRequest) =>
    request<SimulationResponse>('/api/timemachine/simulation', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify(body),
    }),
};
