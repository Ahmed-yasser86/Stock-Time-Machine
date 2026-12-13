export interface Company {
  symbol: string;
  name: string;
  cik: string;
  exchange: string;
  sector: string;
  industry: string;
}

export interface PricePoint {
  date: string;
  open: number;
  high: number;
  low: number;
  close: number;
  volume: number;
}

export interface Filing {
  accessionNumber: string;
  formType: string;
  filedAt: string;
  periodOfReport: string;
  url: string;
  summary: string;
}

export interface Disclosure {
  accessionNumber: string;
  formType: string;
  filedAt: string;
  url: string;
  title: string;
}

export interface NewsItem {
  title: string;
  source: string;
  publishedAt: string;
  url: string;
}

export interface PriceQuote {
  open: number;
  high: number;
  low: number;
  close: number;
  volume: number;
  asOf: string;
}

export interface LiveQuote {
  currentPrice: number;
  change: number;
  percentChange: number;
  high: number;
  low: number;
  previousClose: number;
  asOfUtc: string;
  source: string;
  fromCache: boolean;
}

export interface Outcome {
  price: number | null;
  prices: PricePoint[];
  filings: Filing[];
  liveQuote: LiveQuote | null;
}

export interface CompanySummary {
  symbol: string;
  name: string;
  cik: string;
  exchange: string;
  sector: string;
}

export type NewsSource = 'gdelt' | 'gdelt-cloud' | 'alphavantage' | 'marketaux';

export interface SnapshotResponse {
  company: CompanySummary;
  snapshotDate: string;
  cutoffUtc: string;
  price: PriceQuote;
  recentPrices: PricePoint[];
  filings: Filing[];
  corporateDisclosures: Disclosure[];
  news: NewsItem[];
  newsSource: NewsSource;
  newsRelevance: NewsRelevance;
  outcome: Outcome;
  warnings: string[];
}

export interface NewsRelevance {
  considered: number;
  relevant: number;
  irrelevant: number;
  uncertain: number;
}

export interface SimulationRequest {
  symbol: string;
  entryDate: string;
  amount: number;
  exitDate?: string;
}

export interface SimulationResponse {
  entryPrice: number;
  sharesPurchased: number;
  exitPrice: number | null;
  finalValue: number;
  returnPercentage: number;
  investmentAmount: number;
  entryDate: string;
  exitDate?: string;
  disclaimer: string;
}

export interface MethodologySection {
  heading: string;
  body: string;
}

export interface MethodologyDoc {
  title: string;
  intro: string;
  sections: MethodologySection[];
}

export interface ProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  traceId?: string;
}

export interface KeyMove {
  date: string;
  close: number;
  dailyReturnPct: number;
  zScore: number;
  volumeRatio: number;
  fiveDayMomentumPct: number;
  score: number;
  flags: string[];
  sentimentDirection: 'agree' | 'disagree' | 'neutral' | 'unknown' | string;
}

export interface MarketReaction {
  date: string;
  close: number;
}

export interface MoveFiling {
  accessionNumber: string;
  formType: string;
  filedAt: string;
  url: string;
}

export interface MoveNews {
  id: string;
  title: string;
  source: string;
  publishedAt: string;
  url: string;
  sentimentScore: number | null;
}

export interface SocialSignal {
  id: string;
  provider: string;
  community: string;
  title: string;
  excerpt: string;
  url: string;
  createdAt: string;
  score: number;
  commentCount: number;
  flair: string | null;
}

export interface ArrivalEntry {
  layer: string;
  firstSeen: string | null;
  state: 'observed' | 'silent' | string;
  lagHours: number | null;
  detail: string;
}

export interface MoveEvidence {
  filings: MoveFiling[];
  news: MoveNews[];
  social: SocialSignal[];
  reaction: MarketReaction[];
  unavailableLayers: string[];
  // Proof-of-work for empty news (optional: absent on older payloads).
  newsFetchedLive?: boolean;
  arrival: ArrivalEntry[];
}

export interface WindowSummary {
  tradingDays: number;
  cumulativeReturnPct: number;
  volatility: number;
  maxDrawdownPct: number;
  bestDay: string | null;
  bestDayReturnPct: number;
  worstDay: string | null;
  worstDayReturnPct: number;
  sufficientHistory: boolean;
}

export interface UncertaintyComponent {
  name: string;
  weight: number;
  value: number;
  detail: string;
  status: string;
}

export interface UncertaintyIndex {
  score: number;
  components: UncertaintyComponent[];
  confidence: string;
  version: string;
  model: string;
}

export interface ClusterBrief {
  summary: string;
  keyPoints: string[];
  model: string;
}

export interface TopicCluster {
  labelTerms: string[];
  articleIds: string[];
  representativeTitle: string;
  spanStart: string | null;
  spanEnd: string | null;
  brief: ClusterBrief | null;
  relevanceRate: number | null;
  topCategory: string;
  // Category provenance (Issue 2). Optional so older payloads still render.
  categoryBasis?: string;
  categoryRationale?: string;
}

export interface CompareBriefResponse {
  symbols: string[];
  asOfDate: string;
  newsSource: NewsSource;
  terms: string[];
  brief: ClusterBrief | null;
}

export interface CrossThreadArticle {
  id: string;
  title: string;
  url: string;
}

/**
 * One dimension of the per-dimension similarity contract. `score` is null when
 * the dimension has no evidence (the schema or a label is missing); `reason`
 * then says why. `n` counts the contributing comparisons, `coverage` the share
 * of input with a usable representation, and `nullPercentile` where the score
 * sits among every compared thread pair (null below two scored pairs).
 */
export interface SimilarityDimension {
  dimension: string;
  label: string;
  score: number | null;
  primary: string;
  secondary: Record<string, number>;
  n: number;
  coverage: number;
  nullPercentile: number | null;
  nullN: number;
  explanation: string;
  reason: string | null;
}

/** The dimension vector returned per thread pair when the contract flag is on.
 * Never one fused number. */
export interface SimilarityContract {
  version: string;
  company: SimilarityDimension;
  event: SimilarityDimension;
  topical: SimilarityDimension;
  stance: SimilarityDimension;
  negation: SimilarityDimension;
  temporal: SimilarityDimension;
  narrative: SimilarityDimension;
}

export interface CrossThreadPair {
  aSymbol: string;
  aTitle: string;
  bSymbol: string;
  bTitle: string;
  meanSimilarity: number;
  // Bidirectional best match over both threads' member sets (coverage-aware;
  // the narrative-similarity mechanism used for ranking). Optional on older
  // payloads.
  bestMatch?: number;
  bestMatchShared?: number;
  bestMatchSpecific?: number;
  cohesionA: number | null;
  cohesionB: number | null;
  sharedTerms: string[];
  aMembers: CrossThreadArticle[];
  bMembers: CrossThreadArticle[];
  // Multiplicity: raw and Benjamini-Hochberg adjusted p-values over every
  // tested thread pair; significant means adjusted <= 0.05.
  pValue: number;
  adjustedPValue: number;
  significant: boolean;
  // Present only when the backend feature flags are on; absent otherwise, so
  // the default payload is unchanged.
  dimensions?: SimilarityContract;
}

export interface CompareThreadsResponse {
  symbols: string[];
  asOfDate: string;
  newsSource: NewsSource;
  pairs: CrossThreadPair[];
  duplicatePairsSkipped: number;
  // m: every thread pair tested before the display threshold.
  testedPairs: number;
  embeddingModel: string;
}

export interface CopilotBriefResponse {
  symbol: string;
  asOfDate: string;
  action: string;
  brief: ClusterBrief | null;
}

export interface NoteIssue {
  ref: string;
  verdict: string;
  detail: string;
}

export interface ReviewResponse {
  symbol: string;
  asOfDate: string;
  issues: NoteIssue[];
}

export interface MovesJobResponse {
  jobId: string;
}

export interface ExplainerResponse {
  question: string;
  answer: string;
  citedSections: string[];
  model: string;
}

export interface NarrativesResponse {
  company: CompanySummary;
  asOfDate: string;
  newsSource: NewsSource;
  articlesConsidered: number;
  articlesEvaluated: number;
  articlesClustered: number;
  relevantCount: number;
  irrelevantCount: number;
  uncertainCount: number;
  expansionQueries: number;
  expansionNew: number;
  expansionRelevant: number;
  clusteringMethod: string;
  // Exact embedding model behind the vectors; '' on the TF-IDF path or when
  // embeddings are disabled.
  embeddingModel: string;
  topics: TopicCluster[];
}

export interface NewsCandidate {
  article: { id: string; title: string; source: string; publishedAt: string; url: string };
  decision: string;
  decisionSource: string;
  category: string;
  confidence: number;
  reason: string;
}

export interface ThreadArticlesResponse {
  symbol: string;
  asOfDate: string;
  newsSource: NewsSource;
  requestedCount: number;
  items: NewsCandidate[];
}

export interface CandidatesResponse {
  symbol: string;
  asOfDate: string;
  newsSource: NewsSource;
  items: NewsCandidate[];
}

export interface MovesResponse {
  company: CompanySummary;
  decisionDate: string;
  newsSource: NewsSource;
  summary: WindowSummary;
  keyMoves: KeyMove[];
  evidenceByDate: Record<string, MoveEvidence>;
  windowPrices: PricePoint[];
  uncertainty: UncertaintyIndex;
  regimes: Record<string, 'calm' | 'normal' | 'tense' | 'warming' | string>;
}

export interface HypeCaseRef {
  id: string;
  symbol: string;
  peakDate: string;
  flags: string[];
  completeness: string;
  // Registry-case source provenance (optional: absent on older payloads).
  newsSource?: string;
}

export interface HypeSignal {
  id: string;
  name: string;
  trigger: string;
  // Non-directionality disclosure (Issue 6) + regime-relativity footnote
  // (Issue 8). Optional so older payloads still render.
  directionalNote?: string;
  regimeNote?: string;
  // Structured trigger evidence (Issue 7): text plus thread metadata.
  triggerEvidence: TriggerEvidenceItem[];
  supportingCases: HypeCaseRef[];
  // Steps 4–6 attach here (all optional so v1 renders without them).
  resemblance?: HypeResemblance[];
  brief?: ClusterBrief | null;
  followed?: HypeFollowedCase[];
  followedSummary?: HypeFollowedSummary | null;
}

export interface HypeResemblance {
  caseId: string;
  symbol: string;
  peakDate: string;
  similarity: number;
  // Set-to-set best match when both sides hold full article sets; null when
  // the path compares single vectors (the retrieval cosine is not relabeled).
  bestMatch?: number | null;
  kind: 'strong' | 'pattern' | 'narrative' | string;
  // Registry-case source provenance (optional: absent on older payloads,
  // "" when the vector hit had no registry row).
  newsSource?: string;
  // Exact embedding model behind the similarity (optional on older payloads).
  embeddingModel?: string;
}

export interface HypeFollowedCase {
  caseId: string;
  symbol: string;
  peakDate: string;
  reaction: { date: string; close: number }[];
  // Registry-case source provenance (optional: absent on older payloads).
  newsSource?: string;
}

export interface HypeFollowedSummary {
  // Variable first→last recorded close (secondary, labeled).
  casesWithReaction: number;
  medianMovePct: number | null;
  observedHighPct: number | null;
  observedLowPct: number | null;
  // Fixed +N trading-day horizon (primary).
  horizonTradingDays?: number;
  casesAtHorizon?: number;
  medianHorizonMovePct?: number | null;
  horizonObservedHighPct?: number | null;
  horizonObservedLowPct?: number | null;
  casesIncompleteHorizon?: number;
  // Benchmark adjustment: market-model | market-adjusted | unadjusted | unreliable.
  adjustmentStatus?: string;
  casesMarketAdjusted?: number;
  casesSectorAdjusted?: number;
  casesMarketModel?: number;
  medianMarketAdjustedPct?: number | null;
  medianSectorAdjustedPct?: number | null;
  medianMarketModelArPct?: number | null;
  marketBenchmark?: string;
  sectorBenchmarks?: string[] | null;
  medianBeta?: number | null;
  medianR2?: number | null;
  medianBetaStandardError?: number | null;
  adjustmentNote?: string | null;
}

export interface TriggerEvidenceItem {
  text: string;
  threadSize: number;
  relevanceRate: number | null;
  category: string;
  categoryBasis: string;
  // Majority-vote rationale stored on the thread (optional: absent on
  // older payloads and legacy rows).
  categoryRationale?: string;
}

export interface HypePeak {
  peakDate: string;
  dailyReturnPct: number;
  score: number;
  flags: string[];
  completeness: string;
  signals: HypeSignal[];
  // Freeze-then-read label (Issue 4). Optional so older payloads render.
  recomputedNote?: string;
}

export interface HypeSectorRow {
  symbol: string;
  company: CompanySummary;
  error: string | null;
  peaks: HypePeak[];
}

export interface HypeSectorResponse {
  asOfDate: string;
  newsSource: NewsSource;
  rows: HypeSectorRow[];
}

export interface HypeSignalsResponse {
  company: CompanySummary;
  asOfDate: string;
  newsSource: NewsSource;
  casesConsidered: number;
  peaks: HypePeak[];
}

export const NEWS_COVERAGE_DISCLAIMER =
  'News coverage is best-effort and may be incomplete. Absence of coverage does not mean absence of events.';

export const SIMULATION_DISCLAIMER =
  'This simulation uses raw historical closing prices. Stock splits and dividend payments are not accounted for in this calculation. This is not investment advice.';

export function newsSourceLabel(source: NewsSource | string): string {
  if (source === 'alphavantage') return 'Alpha Vantage';
  if (source === 'marketaux') return 'MarketAux';
  if (source === 'gdelt-cloud') return 'GDELT Cloud';
  return 'GDELT';
}
