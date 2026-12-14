import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useQueries, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  CartesianGrid,
  Legend,
  Line,
  LineChart,
  ReferenceLine,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts';
import { api } from '../lib/api';
import { fmtDate, fmtPct } from '../lib/format';
import { MAX_COMPARE_PICKS, pickColor } from '../lib/palette';
import type { CrossThreadArticle, CrossThreadPair, KeyMove, MovesResponse, NewsSource, TopicCluster } from '../types';
import { AiBriefBlock } from '../components/AiBriefBlock';
import { DimensionScores } from '../components/DimensionScores';
import { Alert, AlertDescription, AlertTitle } from '../components/ui/alert';
import { Badge } from '../components/ui/badge';
import { Button, buttonVariants } from '../components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '../components/ui/card';
import { Input } from '../components/ui/input';
import { Label } from '../components/ui/label';
import { EmptySection, ErrorState } from '../components/StateBlocks';
import { MethodLink } from '../components/MethodLink';
import { SymbolPicker } from '../components/SymbolPicker';
import { groupThreadPairs } from '../lib/pairs';
import { PickTimeoutError, withTimeout } from '../lib/timeout';

// A single pick took ~50 s live and a pair ~2.5 min before the retry storm was
// fixed. This bounds one pick so a stalled request becomes an explicit,
// retryable error instead of an endless spinner.
const PICK_TIMEOUT_MS = 90_000;

/** Seconds since the pending work started; resets when nothing is pending. */
function useElapsedSeconds(active: boolean): number {
  const [seconds, setSeconds] = useState(0);
  useEffect(() => {
    if (!active) {
      setSeconds(0);
      return;
    }
    const started = Date.now();
    const id = setInterval(() => setSeconds(Math.floor((Date.now() - started) / 1000)), 1000);
    return () => clearInterval(id);
  }, [active]);
  return seconds;
}

function parseSymbols(raw: string | null): string[] {
  if (!raw) return [];
  return [...new Set(raw.split(',').map((s) => s.trim().toUpperCase()).filter(Boolean))].slice(
    0,
    MAX_COMPARE_PICKS,
  );
}

interface AlignedSeries {
  symbol: string;
  color: string;
  points: { date: string; value: number }[];
  droppedDays: number;
}

/** Index every pick to 100 on the first date ALL picks traded. Days missing
 * in any pick are dropped for every pick (disclosed, never interpolated). */
function align(responses: { symbol: string; data: MovesResponse }[], order: string[]): {
  series: AlignedSeries[];
  commonDates: string[];
} {
  const byDate = new Map<string, Map<string, number>>();
  for (const { symbol, data } of responses) {
    for (const p of data.windowPrices) {
      if (!byDate.has(p.date)) byDate.set(p.date, new Map());
      byDate.get(p.date)!.set(symbol, p.close);
    }
  }
  const symbols = responses.map((r) => r.symbol);
  const commonDates = [...byDate.entries()]
    .filter(([, m]) => symbols.every((s) => m.has(s)))
    .map(([d]) => d)
    .sort();
  const series: AlignedSeries[] = responses.map(({ symbol, data }) => {
    // A missing first common date would index every series to zero, which
    // reads as a real flat line; callers must treat an empty result as empty.
    const base = commonDates.length > 0 ? byDate.get(commonDates[0])?.get(symbol) ?? 0 : 0;
    return {
      symbol,
      color: pickColor(order.indexOf(symbol)),
      droppedDays: data.windowPrices.length - commonDates.length,
      points: commonDates.map((d) => ({
        date: d,
        value: base > 0 ? (byDate.get(d)!.get(symbol)! / base) * 100 : 0,
      })),
    };
  });
  return { series, commonDates };
}

/**
 * Opt-in AI brief for one shared thread group. Never auto-fetched: each brief
 * costs embeddings-backed grounding + a generation call on the user's key.
 */
function SharedGroupBrief({
  symbols,
  date,
  newsSource,
  terms,
}: {
  symbols: string[];
  date: string;
  newsSource: NewsSource;
  terms: string[];
}) {
  const brief = useQuery({
    queryKey: ['compare-brief', symbols.join(','), date, newsSource, terms.join(',')],
    queryFn: () => api.compareBrief(symbols, date, newsSource, terms),
    enabled: false,
    staleTime: 5 * 60_000,
    retry: 1,
  });

  if (brief.isPending && brief.fetchStatus !== 'idle') {
    return (
      <p className="mt-2 text-xs text-fg-dim" aria-busy="true">
        Briefing vocabulary group…
      </p>
    );
  }

  if (brief.isSuccess && brief.data.brief) {
    return (
      <div className="mt-2">
        <AiBriefBlock brief={brief.data.brief} context="vocabulary group, per-pick citations — verify against the lenses" />
      </div>
    );
  }

  return (
    <div className="mt-2">
      <Button size="sm" variant="outline" onClick={() => brief.refetch()} disabled={brief.isFetching}>
        {brief.isFetching ? 'Briefing…' : 'AI brief this vocabulary group'}
      </Button>
      {(brief.isError || (brief.isSuccess && !brief.data.brief)) && (
        <p className="mt-1 text-xs text-fg-dim">
          No brief available — nothing matched across picks, or the model declined. The threads above stand on their own.
        </p>
      )}
    </div>
  );
}

/**
 * One potentially-related thread pair: discovery score plus the separate
 * dimensions behind it (cohesion per thread, thread-level mean, shared
 * terms) and expandable full membership with canonical links. Titles are
 * labels; the member lists are the evidence.
 */
function PairMembers({ label, members }: { label: string; members: CrossThreadArticle[] }) {
  const [open, setOpen] = useState(false);
  return (
    <div>
      <button
        type="button"
        onClick={() => setOpen((v) => !v)}
        aria-expanded={open}
        className="text-xs text-primary underline-offset-4 hover:underline"
      >
        {open ? 'Hide' : 'Show'} articles in this thread ({members.length})
      </button>
      {open && (
        <div className="mt-1">
          <p className="text-xs font-medium text-fg-dim">
            Articles in this thread ({members.length}) — {label}
          </p>
          <ul className="mt-1 space-y-1">
            {members.map((m) => (
              <li key={m.id} className="text-sm">
                {m.url ? (
                  <a
                    href={m.url}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="underline decoration-dotted underline-offset-2 hover:text-fg"
                  >
                    {m.title || '(untitled article)'}
                  </a>
                ) : (
                  <span>{m.title || '(untitled article)'}</span>
                )}
                <span className="block font-mono text-[11px] text-fg-dim">{m.id}</span>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}

function PairCard({
  pair: p,
  date,
  newsSource,
  testedPairs,
}: {
  pair: CrossThreadPair;
  date: string;
  newsSource: NewsSource;
  testedPairs: number;
}) {
  const fmtCoh = (c: number | null) => (c === null || c === undefined ? 'n/a (singleton)' : c.toFixed(3));
  return (
    <li className="rounded-lg border border-border p-3 text-sm">
      <p className="flex flex-wrap items-center gap-2">
        <Badge variant="secondary" className="font-mono tabular">
          {p.bestMatch !== undefined ? p.bestMatch.toFixed(3) : 'n/a'}
        </Badge>
        <span className="text-xs text-fg-dim">bidirectional best match (BBM, 0–1) — verify, don&apos;t trust</span>
      </p>
      <p className="mt-1 text-xs text-fg-dim">
        thread cohesion {fmtCoh(p.cohesionA)} · {fmtCoh(p.cohesionB)} · cross-thread mean {p.meanSimilarity.toFixed(3)}
        {p.sharedTerms.length > 0 ? ` · shared terms: ${p.sharedTerms.join(', ')}` : ' · no shared label terms'}
      </p>
      <p className="mt-1 text-xs text-fg-dim">
        multiplicity: raw p {p.pValue.toExponential(2)} · Benjamini–Hochberg adjusted{' '}
        {p.adjustedPValue.toExponential(2)} ·{' '}
        {p.significant
          ? `significant at q=0.05 (false-discovery control across all ${testedPairs} tested pairs, not this pair alone)`
          : `not significant at q=0.05 after Benjamini–Hochberg correction across all ${testedPairs} tested pairs`}
      </p>
      {p.dimensions && <DimensionScores contract={p.dimensions} />}
      <div className="mt-1 flex flex-col gap-1">
        <Link
          to={`/moves?symbol=${p.aSymbol}&date=${date}&newsSource=${newsSource}`}
          className="underline-offset-4 hover:underline"
        >
          <span className="font-mono">{p.aSymbol}:</span> {p.aTitle}
        </Link>
        <PairMembers label={`${p.aSymbol} thread`} members={p.aMembers} />
        <Link
          to={`/moves?symbol=${p.bSymbol}&date=${date}&newsSource=${newsSource}`}
          className="underline-offset-4 hover:underline"
        >
          <span className="font-mono">{p.bSymbol}:</span> {p.bTitle}
        </Link>
        <PairMembers label={`${p.bSymbol} thread`} members={p.bMembers} />
      </div>
    </li>
  );
}

export default function Compare() {
  const [params, setParams] = useSearchParams();
  const picks = parseSymbols(params.get('symbols'));
  const date = params.get('date')?.trim() ?? '';
  const newsSource = (params.get('newsSource') as NewsSource | null) ?? 'gdelt-cloud';

  const picksKey = picks.join('|');
  const queryClient = useQueryClient();
  const selectionKey = `${picksKey}|${date}|${newsSource}`;
  // Cancellation is remembered per selection: changing picks/date/source
  // makes the old flag inapplicable without an effect that resets it.
  const [cancelledKey, setCancelledKey] = useState<string | null>(null);
  const cancelled = cancelledKey === selectionKey;
  useEffect(() => {
    document.title =
      picks.length > 0 && date
        ? `${picks.join(' vs ')} · to ${fmtDate(date)} — Stock Time Machine`
        : 'Compare companies — Stock Time Machine';
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [picksKey, date]);

  const results = useQueries({
    queries: picks.map((symbol) => ({
      queryKey: ['moves', symbol, date, newsSource],
      queryFn: ({ signal }: { signal: AbortSignal }) =>
        withTimeout((inner) => api.moves(symbol, date, newsSource, inner), signal, PICK_TIMEOUT_MS),
      enabled: symbol !== '' && date !== '',
      staleTime: 5 * 60_000,
      // A deadline is not a transient network blip: retrying it doubles the
      // wait. The user gets an explicit Retry instead.
      retry: (failureCount: number, error: unknown) =>
        !(error instanceof PickTimeoutError) && failureCount < 1,
    })),
  });

  const cancelPicks = () => {
    setCancelledKey(selectionKey);
    void queryClient.cancelQueries({
      predicate: (q) =>
        q.queryKey[0] === 'moves' &&
        q.queryKey[2] === date &&
        q.queryKey[3] === newsSource &&
        picks.includes(String(q.queryKey[1])),
    });
  };
  const retryPicks = () => {
    setCancelledKey(null);
    for (const r of results)
      if (r.isError || r.isPending) void r.refetch();
  };

  const setPicks = (next: string[]) => {
    const p: Record<string, string> = { date, newsSource };
    if (next.length > 0) p.symbols = next.join(',');
    setParams(p, { replace: true });
  };

  const ready = results
    .map((r, i) => ({ symbol: picks[i], r }))
    .filter((x) => x.r.isSuccess && x.r.data.summary.sufficientHistory)
    .map((x) => ({ symbol: x.symbol, data: x.r.data! }));
  const failed = results
    .map((r, i) => ({ symbol: picks[i], r }))
    .filter((x) => x.r.isError);
  const pending = results.some((r) => r.isPending);
  const elapsed = useElapsedSeconds(pending && !cancelled);
  const thin = results
    .map((r, i) => ({ symbol: picks[i], r }))
    .filter((x) => x.r.isSuccess && !x.r.data.summary.sufficientHistory);

  const { series, commonDates } = ready.length >= 2 ? align(ready, picks) : { series: [], commonDates: [] };
  const rows = ready.length >= 2 ? commonDates.map((d, i) => {
    const row: Record<string, string | number> = { date: d };
    for (const s of series) row[s.symbol] = Number(s.points[i].value.toFixed(2));
    return row;
  }) : [];
  // Indexed performance starts at 100 by construction. Anchor the y-axis to
  // that baseline (plus padding) instead of letting auto-domain crop the
  // shared start away and magnify small differences.
  const indexedValues = rows.flatMap((row) => series.map((s) => Number(row[s.symbol])));
  const indexedMin = indexedValues.length > 0 ? Math.min(100, ...indexedValues) : 100;
  const indexedMax = indexedValues.length > 0 ? Math.max(100, ...indexedValues) : 100;
  const indexedPad = (indexedMax - indexedMin) * 0.05 || 1;
  const indexedDomain: [number, number] = [indexedMin - indexedPad, indexedMax + indexedPad];

  // Shared move dates: same calendar day in ≥2 picks' top-5. Co-occurrence is
  // observation, never joint causation — each move keeps its own evidence.
  const sharedMoves = (() => {
    const byDate = new Map<string, { symbol: string; move: KeyMove }[]>();
    for (const { symbol, data } of ready) {
      for (const move of data.keyMoves) {
        if (!byDate.has(move.date)) byDate.set(move.date, []);
        byDate.get(move.date)!.push({ symbol, move });
      }
    }
    return [...byDate.entries()]
      .filter(([, v]) => new Set(v.map((x) => x.symbol)).size >= 2)
      .sort(([a], [b]) => (a < b ? 1 : -1));
  })();

  // Regime agreement: share of common trading days where every loaded pick
  // carries the same regime label. Descriptive overlap, not a signal.
  const regimeAgreement = (() => {
    if (ready.length < 2 || commonDates.length === 0) return null;
    let agree = 0;
    for (const d of commonDates) {
      const labels = ready.map(({ data }) => data.regimes?.[d]);
      if (labels.every((l) => l && l === labels[0])) agree++;
    }
    return agree / commonDates.length;
  })();
  // Missing labels count as disagreement in the share above (a pick that
  // cannot label a day does not agree with one that can).
  const regimeDaysMissingLabel =
    regimeAgreement === null
      ? 0
      : commonDates.filter((d) => ready.some(({ data }) => !data.regimes?.[d])).length;

  // Semantic thread join (primary): server-side embedding cosine across picks.
  // Lexical vocabulary groups below remain as the deterministic fallback view
  // and as the source of terms for opt-in shared-story briefs.
  const threadsQuery = useQuery({
    queryKey: ['compare-threads', picks.join(','), date, newsSource],
    queryFn: () => api.compareThreads(picks.slice(0, 2), date, newsSource),
    enabled: ready.length >= 2,
    staleTime: 5 * 60_000,
    retry: 1,
  });

  // Cross-company threads: narratives per pick (enabled as each pick's moves
  // resolve), joined by shared label vocabulary (≥2 of 3 terms). Deterministic,
  // zero extra quota beyond the per-pick narratives calls themselves.
  const threadResults = useQueries({
    queries: picks.map((symbol) => ({
      queryKey: ['narratives', symbol, date, newsSource],
      queryFn: () => api.narratives(symbol, date, newsSource),
      enabled: results[picks.indexOf(symbol)]?.isSuccess ?? false,
      staleTime: 5 * 60_000,
      retry: 1,
    })),
  });
  const threadsPending = threadResults.some((r) => r.isPending);
  const threadGroups = groupThreadPairs(threadsQuery.data?.pairs ?? []);
  const sharedThreads = (() => {
    const all: { symbol: string; thread: TopicCluster }[] = [];
    threadResults.forEach((r, i) => {
      if (r.isSuccess && r.data) {
        for (const thread of r.data.topics) all.push({ symbol: picks[i], thread });
      }
    });
    const groups: { terms: string[]; items: { symbol: string; thread: TopicCluster }[] }[] = [];
    for (const item of all) {
      const set = new Set(item.thread.labelTerms);
      const hit = groups.find(
        (g) => g.items.every((x) => x.symbol !== item.symbol) &&
          g.terms.filter((t) => set.has(t)).length >= 2,
      );
      if (hit) {
        hit.items.push(item);
        hit.terms = [...new Set([...hit.terms, ...item.thread.labelTerms])].slice(0, 6);
      } else {
        groups.push({ terms: [...item.thread.labelTerms], items: [item] });
      }
    }
    return groups
      .filter((g) => new Set(g.items.map((x) => x.symbol)).size >= 2)
      .sort((a, b) => b.items.length - a.items.length);
  })();

  return (
    <div className="space-y-6">
      <div className="space-y-2">
        <h1 className="font-display text-3xl font-semibold tracking-tight">Compare companies</h1>
        <p className="text-sm text-fg-muted">
          Relative performance on one normalized axis — every pick indexed to 100 on the first
          date all of them traded, all cut off at the same decision date. Not raw prices, never
          mixed timelines.
        </p>
      </div>

      <Card>
        <CardHeader>
          <CardTitle className="text-base">Picks &amp; decision date</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <SymbolPicker picks={picks} onChange={setPicks} />
          <div className="max-w-xs space-y-1">
            <Label htmlFor="compare-date">Decision date (shared cutoff)</Label>
            <Input
              id="compare-date"
              type="date"
              value={date}
              max={new Date().toISOString().slice(0, 10)}
              onChange={(e) => setParams({ symbols: picks.join(','), date: e.target.value, newsSource }, { replace: true })}
            />
          </div>
        </CardContent>
      </Card>

      {picks.length === 0 || date === '' ? (
        <EmptySection
          title="Choose companies and a date"
          body={`Pick up to ${MAX_COMPARE_PICKS} companies and one shared decision date. Prices come from the cache with no extra provider cost; an empty news window may still trigger one bounded live read per pick.`}
        />
      ) : (
        <>
          {pending && !cancelled && (
            <div className="space-y-2">
              <ol aria-label="Per-pick loading progress" aria-busy="true" className="space-y-1 text-sm">
                {results.map((r, i) => (
                  <li key={picks[i]} className="flex items-baseline gap-2">
                    <span aria-hidden="true">{r.isPending ? '◌' : r.isError ? '✕' : '✓'}</span>
                    <span className={r.isPending ? 'text-fg' : 'text-fg-muted'}>
                      <span className="font-mono">{picks[i]}</span>
                      <span className="text-xs text-fg-dim">
                        {' '}
                        — {r.isPending ? `detecting key movements… (${elapsed}s)` : r.isError ? 'failed (isolated below)' : 'loaded'}
                      </span>
                    </span>
                  </li>
                ))}
              </ol>
              <Button variant="outline" size="sm" onClick={cancelPicks}>
                Cancel
              </Button>
            </div>
          )}
          {cancelled && (
            <Alert>
              <AlertTitle>Comparison cancelled</AlertTitle>
              <AlertDescription>
                <p>In-flight picks were aborted in the browser; picks already loaded still show below.</p>
                <Button variant="outline" size="sm" className="mt-2" onClick={retryPicks}>
                  Retry remaining picks
                </Button>
              </AlertDescription>
            </Alert>
          )}
          {failed.map(({ symbol, r }) => (
            <ErrorState
              key={symbol}
              error={r.error}
              fallback={`${symbol} could not be loaded — it is excluded, the rest still compare.`}
              onRetry={() => r.refetch()}
            />
          ))}
          {thin.map(({ symbol }) => (
            <Alert key={symbol}>
              <AlertTitle>{symbol}: insufficient history</AlertTitle>
              <AlertDescription>
                Fewer than 30 trading days before {fmtDate(date)} — excluded from the comparison rather than shown partially.
              </AlertDescription>
            </Alert>
          ))}

          {ready.length >= 2 && (
            <>
              <Card>
                <CardHeader>
                  <CardTitle className="text-base">Relative performance (indexed to 100)</CardTitle>
                  <p className="text-xs text-fg-dim">
                    {commonDates.length} shared trading days from {fmtDate(commonDates[0])} to{' '}
                    {fmtDate(commonDates[commonDates.length - 1])}. Days missing in any pick are
                    dropped for all picks — never interpolated
                    {series.some((s) => s.droppedDays > 0)
                      ? ` (dropped: ${series.map((s) => `${s.symbol} ${s.droppedDays}`).join(', ')})`
                      : ''}.
                  </p>
                </CardHeader>
                <CardContent>
                  {commonDates.length === 0 ? (
                    <Alert>
                      <AlertTitle>No overlapping trading days</AlertTitle>
                      <AlertDescription>
                        These picks share no trading day inside the cutoff, so they cannot be aligned
                        without interpolation. Try another date or another company.
                      </AlertDescription>
                    </Alert>
                  ) : (
                  <div
                    className="h-80"
                    role="img"
                    aria-label={`Indexed closes for ${picks.join(', ')}, each indexed to 100 on ${commonDates[0]}, through ${commonDates[commonDates.length - 1]}`}
                  >
                    <ResponsiveContainer width="100%" height="100%">
                      <LineChart data={rows} margin={{ top: 8, right: 16, bottom: 8, left: 0 }}>
                        <CartesianGrid strokeDasharray="3 3" stroke="var(--color-border-subtle)" />
                        <XAxis dataKey="date" tickFormatter={(d: string) => fmtDate(d)} minTickGap={48} tick={{ fontSize: 11 }} />
                        <YAxis
                          tick={{ fontSize: 11 }}
                          domain={indexedDomain}
                          tickFormatter={(v: number) => v.toFixed(0)}
                        />
                        <Tooltip
                          labelFormatter={(d) => fmtDate(String(d))}
                          formatter={(v, name) => [`${Number(v).toFixed(2)} (index, start = 100)`, name]}
                        />
                        <Legend />
                        {series.map((s) => (
                          <Line
                            key={s.symbol}
                            type="monotone"
                            dataKey={s.symbol}
                            stroke={s.color}
                            strokeWidth={2}
                            dot={false}
                            name={s.symbol}
                          />
                        ))}
                        <ReferenceLine
                          y={100}
                          stroke="var(--color-fg-dim)"
                          strokeDasharray="4 3"
                          label={{ value: 'start = 100', fill: 'var(--color-fg-dim)', fontSize: 11, position: 'insideBottomLeft' }}
                        />
                        <ReferenceLine
                          x={commonDates[commonDates.length - 1]}
                          stroke="var(--color-temporal)"
                          strokeWidth={2}
                          label={{
                            value: commonDates[commonDates.length - 1] === date ? 'decision' : 'last shared day',
                            fill: 'var(--color-temporal)',
                            fontSize: 11,
                          }}
                        />
                      </LineChart>
                    </ResponsiveContainer>
                  </div>
                  )}
                </CardContent>
              </Card>

              <Card>
                <CardHeader>
                  <div className="flex flex-wrap items-center gap-2">
                    <CardTitle className="text-base">Window stats per pick</CardTitle>
                    <MethodLink anchor="key-moves-last-100-trading-days" />
                  </div>
                  <p className="text-xs text-fg-dim">
                    Each row summarizes that pick's own window (up to 100 trading days, deterministic, same engine as
                    Lens) — not necessarily the shared period in the chart above. Return uses raw closes;
                    splits and dividends are not adjusted.
                  </p>
                </CardHeader>
                <CardContent className="overflow-x-auto">
                  <table className="w-full text-sm">
                    <thead>
                      <tr className="border-b border-border text-left text-xs text-fg-dim">
                        <th className="py-2 pr-4 font-medium">Pick</th>
                        <th className="py-2 pr-4 font-medium">Window return</th>
                        <th className="py-2 pr-4 font-medium">Volatility (ann.)</th>
                        <th className="py-2 pr-4 font-medium">Max drawdown</th>
                        <th className="py-2 pr-4 font-medium">Best day</th>
                        <th className="py-2 font-medium">Worst day</th>
                      </tr>
                    </thead>
                    <tbody>
                      {ready.map(({ symbol, data }) => (
                        <tr key={symbol} className="border-b border-border-subtle">
                          <td className="py-2 pr-4">
                            <span
                              className="font-mono font-medium"
                              style={{ borderLeft: `4px solid ${pickColor(picks.indexOf(symbol))}`, paddingLeft: 8 }}
                            >
                              {symbol}
                            </span>
                            <span className="block text-xs text-fg-dim">
                              {data.summary.tradingDays} trading days · {fmtDate(data.windowPrices[0]?.date)}–{fmtDate(data.windowPrices[data.windowPrices.length - 1]?.date)}
                            </span>
                          </td>
                          <td className="py-2 pr-4 font-mono tabular">
                            {data.summary.cumulativeReturnPct > 0 ? '+' : ''}
                            {data.summary.cumulativeReturnPct.toFixed(2)}%
                          </td>
                          <td className="py-2 pr-4 font-mono tabular">{data.summary.volatility.toFixed(2)}%</td>
                          <td className="py-2 pr-4 font-mono tabular">{fmtPct(data.summary.maxDrawdownPct)}</td>
                          <td className="py-2 pr-4 font-mono tabular">
                            {data.summary.bestDay ? `${fmtDate(data.summary.bestDay)} (${fmtPct(data.summary.bestDayReturnPct)})` : '—'}
                          </td>
                          <td className="py-2 font-mono tabular">
                            {data.summary.worstDay ? `${fmtDate(data.summary.worstDay)} (${fmtPct(data.summary.worstDayReturnPct)})` : '—'}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </CardContent>
              </Card>

              <Card>
                <CardHeader>
                  <CardTitle className="text-base">Same-day top-5 moves</CardTitle>
                  <p className="text-xs text-fg-dim">
                    Calendar days in ≥2 picks' top-5. Same-day movement is co-occurrence, never
                    joint causation — each move keeps its own evidence behind its lens link. A day
                    marked “directions differ” moved in opposite directions across picks.
                  </p>
                </CardHeader>
                <CardContent>
                  {sharedMoves.length === 0 ? (
                    <p className="text-sm text-fg-muted">
                      No shared dates: these picks' biggest moves happened on different days.
                    </p>
                  ) : (
                    <ul className="space-y-2">
                      {sharedMoves.map(([d, items]) => (
                        <li key={d} className="rounded-lg border border-border p-3 text-sm">
                          <p className="flex flex-wrap items-center gap-2 font-medium">
                            {fmtDate(d)}
                            {new Set(
                              items
                                .map((x) => Math.sign(x.move.dailyReturnPct))
                                .filter((sign) => sign !== 0),
                            ).size > 1 && <Badge variant="outline">directions differ</Badge>}
                          </p>
                          <div className="mt-1 flex flex-wrap gap-2">
                            {items.map(({ symbol, move }, j) => (
                              <Link
                                key={`${symbol}-${j}`}
                                to={`/moves?symbol=${symbol}&date=${date}&newsSource=${newsSource}&move=${move.date}`}
                                className={buttonVariants({ variant: 'outline', size: 'sm' })}
                              >
                                <span aria-hidden="true">{move.dailyReturnPct > 0 ? '▲' : move.dailyReturnPct < 0 ? '▼' : '■'}</span>{' '}
                                {symbol} {move.dailyReturnPct > 0 ? '+' : ''}
                                {move.dailyReturnPct.toFixed(2)}%
                                {move.flags.length > 0 ? ` · ${move.flags.join(', ')}` : ''}
                              </Link>
                            ))}
                          </div>
                        </li>
                      ))}
                    </ul>
                  )}
                </CardContent>
              </Card>

              {regimeAgreement !== null && (
                <Card>
                  <CardHeader>
                    <div className="flex flex-wrap items-center gap-2">
                      <CardTitle className="text-base">Regime overlap</CardTitle>
                      <MethodLink anchor="market-regimes" />
                    </div>
                  </CardHeader>
                  <CardContent className="space-y-2">
                    <p className="text-sm">
                      All loaded picks share the same volatility regime on{' '}
                      <strong className="font-mono tabular">
                        {(regimeAgreement * 100).toFixed(0)}%
                      </strong>{' '}
                      of {commonDates.length} shared trading days
                      {regimeDaysMissingLabel > 0
                        ? ` (${regimeDaysMissingLabel} day(s) where a pick has no regime label count as disagreement)`
                        : ''}
                      . Descriptive overlap of realized volatility — not a signal, and
                      window-relative per pick.
                    </p>
                    <div
                      role="img"
                      aria-label={`Regime dots every 5th shared trading day per pick: ${ready.map(({ symbol }) => symbol).join(', ')}`}
                      className="space-y-1"
                    >
                      {ready.map(({ symbol, data }, i) => (
                        <p key={symbol} className="flex items-center gap-2 text-xs">
                          <span className="w-14 shrink-0 font-mono font-medium" style={{ borderLeft: `4px solid ${pickColor(i)}`, paddingLeft: 6 }}>
                            {symbol}
                          </span>
                          <span className="flex flex-wrap gap-x-1 font-mono" aria-hidden="true">
                            {commonDates
                              .filter((_, di) => di % 5 === 0)
                              .map((d) => {
                                const r = data.regimes?.[d] ?? '?';
                                return (
                                  <span
                                    key={d}
                                    title={`${fmtDate(d)}: ${r}`}
                                    className={
                                      r === 'tense'
                                        ? 'text-temporal'
                                        : r === 'calm'
                                          ? 'text-gain'
                                          : r === 'normal'
                                            ? 'text-fg-muted'
                                            : 'text-fg-dim'
                                    }
                                  >
                                    {r === 'tense' ? '●' : r === 'calm' ? '○' : r === 'normal' ? '◐' : '·'}
                                  </span>
                                );
                              })}
                          </span>
                        </p>
                      ))}
                      <p className="text-[11px] text-fg-dim">
                        Every 5th shared trading day, oldest → newest. ● tense · ◐ normal · ○ calm · · warming/unknown. Color never carries meaning alone — hover any dot for date + label.
                      </p>
                    </div>
                  </CardContent>
                </Card>
              )}

              <Card>
                <CardHeader>
                  <div className="flex flex-wrap items-center gap-2">
                    <CardTitle className="text-base">Potentially related threads</CardTitle>
                    <MethodLink anchor="cross-company-comparison" />
                  </div>
                  <p className="text-xs text-fg-dim">
                    Cross-company thread pairs ranked by cross-thread mean embedding similarity.
                    Similarity is a discovery signal, not proof of a shared narrative. Open both
                    threads and inspect the underlying articles.
                  </p>
                </CardHeader>
                <CardContent>
                  {threadsQuery.isPending ? (
                    <p className="text-sm text-fg-muted" aria-busy="true">
                      Embedding threads per pick and joining…
                    </p>
                  ) : threadsQuery.isError ? (
                    <ErrorState
                      error={threadsQuery.error}
                      fallback="Thread comparison could not be computed."
                      onRetry={() => threadsQuery.refetch()}
                    />
                  ) : threadsQuery.data.pairs.length === 0 ? (
                    <p className="text-sm text-fg-muted">
                      No related threads: these picks were covered as different stories. The
                      vocabulary groups below still stand.
                    </p>
                  ) : (
                    <>
                      {threadGroups.related.length > 0 ? (
                        <ul className="space-y-2">
                          {threadGroups.related.map((p, i) => (
                            <PairCard key={i} pair={p} date={date} newsSource={newsSource} testedPairs={threadsQuery.data.testedPairs} />
                          ))}
                        </ul>
                      ) : (
                        <p className="text-sm text-fg-muted">
                          No pair joins two multi-article threads. Only the provisional
                          singleton leads below remain.
                        </p>
                      )}
                      {threadGroups.provisional.length > 0 && (
                        <div className="mt-4 space-y-2 border-t border-border-subtle pt-3">
                          <p className="text-xs font-medium text-fg-dim">
                            Provisional: pairs touching a singleton thread
                          </p>
                          <p className="text-xs text-fg-dim">
                            A one-article thread has no cross-thread mean beyond its single
                            pair, so these are leads to inspect, never ranked relationships.
                          </p>
                          <ul className="space-y-2">
                            {threadGroups.provisional.map((p, i) => (
                              <PairCard key={i} pair={p} date={date} newsSource={newsSource} testedPairs={threadsQuery.data.testedPairs} />
                            ))}
                          </ul>
                        </div>
                      )}
                      <p className="mt-2 text-xs text-fg-dim">
                        {threadsQuery.data.testedPairs} thread pair(s) tested
                        {threadsQuery.data.embeddingModel
                          ? ` · embedding model ${threadsQuery.data.embeddingModel}`
                          : ''}
                        . Adjusted values control the false-discovery share, not any single
                        pair.
                      </p>
                      {threadsQuery.data.duplicatePairsSkipped > 0 && (
                        <p className="mt-2 text-xs text-fg-dim">
                          {threadsQuery.data.duplicatePairsSkipped} identical-content pair(s)
                          excluded — the same story in both caches is one story twice, not a
                          cross-company relationship.
                        </p>
                      )}
                    </>
                  )}
                </CardContent>
              </Card>

              <Card>
                <CardHeader>
                  <div className="flex flex-wrap items-center gap-2">
                    <CardTitle className="text-base">Shared topic vocabulary</CardTitle>
                    <MethodLink anchor="cross-company-comparison" />
                  </div>
                  <p className="text-xs text-fg-dim">
                    Thread groups sharing label terms (vocabulary overlap). A separate,
                    weaker discovery layer than embedding similarity above — shared words
                    are not evidence of a shared narrative. Open each thread in its own
                    lens to verify.
                  </p>
                </CardHeader>
                <CardContent>
                  {threadsPending ? (
                    <p className="text-sm text-fg-muted" aria-busy="true">
                      Clustering threads per pick…
                    </p>
                  ) : sharedThreads.length === 0 ? (
                    <p className="text-sm text-fg-muted">
                      No shared threads: these picks were covered as different stories.
                    </p>
                  ) : (
                    <ul className="space-y-2">
                      {sharedThreads.map((g, i) => (
                        <li key={i} className="rounded-lg border border-border p-3 text-sm">
                          <p className="font-mono">{g.terms.join(' · ')}</p>
                          <SharedGroupBrief
                            symbols={[...new Set(g.items.map((x) => x.symbol))]}
                            date={date}
                            newsSource={newsSource}
                            terms={g.terms.slice(0, 6)}
                          />
                          <div className="mt-1 flex flex-wrap gap-2">
                            {g.items.map(({ symbol, thread }, j) => (
                              <Link
                                key={`${symbol}-${j}`}
                                to={`/moves?symbol=${symbol}&date=${date}&newsSource=${newsSource}`}
                                className={buttonVariants({ variant: 'outline', size: 'sm' })}
                              >
                                {symbol}: {thread.representativeTitle.slice(0, 60)}
                                {thread.representativeTitle.length > 60 ? '…' : ''}
                              </Link>
                            ))}
                          </div>
                        </li>
                      ))}
                    </ul>
                  )}
                </CardContent>
              </Card>

              <div className="flex flex-wrap gap-2">
                {ready.map(({ symbol }) => (
                  <Link
                    key={symbol}
                    to={`/moves?symbol=${symbol}&date=${date}&newsSource=${newsSource}`}
                    className={buttonVariants({ variant: 'outline', size: 'sm' })}
                  >
                    Open {symbol} lens
                  </Link>
                ))}
              </div>
            </>
          )}

          {ready.length === 1 && !pending && (
            <Alert>
              <AlertTitle>Only one pick loaded</AlertTitle>
              <AlertDescription>
                Comparison needs at least two healthy picks. Add another company or fix the failed one above.
              </AlertDescription>
            </Alert>
          )}
        </>
      )}
    </div>
  );
}
