import { Link } from 'react-router-dom';
import { fmtDate, fmtMoney } from '../lib/format';
import { adjustmentLabel } from '../lib/hypeLabels';
import { newsSourceLabel, type HypeSignal, type NewsSource } from '../types';
import { AiBriefBlock } from './AiBriefBlock';
import { Badge } from './ui/badge';
import { Button } from './ui/button';
import { Card, CardContent, CardHeader, CardTitle } from './ui/card';
import { useState } from 'react';

// Signed percent with explicit +/− and em-dash for null (never 0-filled:
// null means unmeasured, not flat).
function formatSignedPct(value: number | null | undefined): string {
  if (value === null || value === undefined) return '—';
  const sign = value > 0 ? '+' : '';
  return `${sign}${value.toFixed(2)}%`;
}

/**
 * One detected hype signal. Deterministic trigger + concrete evidence refs
 * always render; resemblance (Step 4), LLM brief (Step 5), and realized
 * aftermath (Step 6) render only when the API attaches them. Supporting
 * cases deep-link to their moves investigation. Incomplete supporting cases
 * are flagged, never hidden.
 */
export function SignalCard({
  signal,
  newsSource,
  onBrief,
  briefBusy,
}: {
  signal: HypeSignal;
  newsSource: NewsSource;
  onBrief?: () => void;
  briefBusy?: boolean;
}) {
  const [followedOpen, setFollowedOpen] = useState(false);

  return (
    <Card>
      <CardHeader>
        <div className="flex flex-wrap items-center gap-2">
          <CardTitle className="text-base">{signal.name}</CardTitle>
          <Badge variant="secondary" className="font-mono">{signal.id}</Badge>
        </div>
        <p className="text-xs text-fg-dim">{signal.trigger}</p>
        {signal.directionalNote && (
          <p className="text-xs text-fg-dim italic">{signal.directionalNote}</p>
        )}
      </CardHeader>
      <CardContent className="space-y-3">
        <div>
          <p className="text-xs font-medium text-fg-dim">Triggering evidence</p>
          <ul className="mt-1 list-disc space-y-1 pl-5 text-sm">
            {signal.triggerEvidence.map((e, i) => (
              <li key={i}>
                {e.text}
                {e.threadSize > 0 && (
                  <span className="text-xs text-fg-dim">
                    {' '}· {e.threadSize} article{e.threadSize === 1 ? '' : 's'}
                    {e.relevanceRate !== null && e.relevanceRate !== undefined
                      ? ` · relevance ${Math.round(e.relevanceRate * 100)}%` : ''}
                    {e.categoryBasis ? ` · ${e.categoryBasis}` : ''}
                  </span>
                )}
                {e.categoryRationale && (
                  <span className="block text-xs text-fg-dim italic">{e.categoryRationale}</span>
                )}
              </li>
            ))}
          </ul>
        </div>

        <div data-tour="supporting">
          <p className="text-xs font-medium text-fg-dim">
            Seen before in {signal.supportingCases.length} historical case(s)
          </p>
          {signal.supportingCases.length === 0 ? (
            <p className="mt-1 text-sm text-fg-muted">
              First occurrence in the case library — no prior cases fired this trigger.
            </p>
          ) : (
            <div className="mt-1 flex flex-wrap gap-2">
              {signal.supportingCases.map((c) => (
                <Link
                  key={c.id}
                  to={`/moves?symbol=${encodeURIComponent(c.symbol)}&date=${c.peakDate}&newsSource=${c.newsSource || newsSource}`}
                  className="rounded-full border border-border px-3 py-1 font-mono text-xs hover:border-primary hover:text-fg"
                  title={`Open ${c.symbol} peak ${c.peakDate}${c.newsSource ? ` (${newsSourceLabel(c.newsSource)})` : ''}`}
                >
                  {c.symbol} {c.peakDate}
                  {c.newsSource && (
                    <span className="ml-1 text-fg-dim">[{newsSourceLabel(c.newsSource)}]</span>
                  )}
                  {c.completeness !== 'full' && (
                    <span className="ml-1 text-fg-dim">({c.completeness} data)</span>
                  )}
                </Link>
              ))}
            </div>
          )}
          {signal.regimeNote && (
            <p className="mt-1 text-xs text-fg-dim italic">{signal.regimeNote}</p>
          )}
        </div>

        {signal.resemblance && signal.resemblance.length > 0 && (
          <div>
            <p className="text-xs font-medium text-fg-dim">Resembles past peaks (embedding similarity)</p>
            <ul className="mt-1 space-y-1 text-sm">
              {signal.resemblance.map((r) => (
                <li key={r.caseId}>
                  <Badge
                    variant="secondary"
                    className="mr-1 font-mono text-[10px]"
                    title={
                      r.kind === 'strong'
                        ? 'Matched by both the structural and narrative queries'
                        : r.kind === 'pattern'
                          ? 'Matched by the structural pattern query'
                          : 'Matched by the narrative (topic-sensitive) query'
                    }
                  >
                    {r.kind === 'strong' ? 'strong match' : r.kind === 'pattern' ? 'pattern match' : 'narrative match'}
                  </Badge>
                  <Link
                    to={`/moves?symbol=${encodeURIComponent(r.symbol)}&date=${r.peakDate}&newsSource=${r.newsSource || newsSource}`}
                    className="font-mono underline decoration-dotted underline-offset-2 hover:text-fg"
                  >
                    {r.symbol} {r.peakDate}
                  </Link>{' '}
                  {r.newsSource && (
                    <span className="text-xs text-fg-dim">[{newsSourceLabel(r.newsSource)}] </span>
                  )}
                  <span className="text-xs text-fg-dim">similarity {r.similarity.toFixed(3)} (cosine 0–1)
                    {r.bestMatch !== undefined && ` · best match ${r.bestMatch.toFixed(3)}`} — resemblance, not relatedness proof</span>
                  {r.embeddingModel && (
                    <span className="ml-1 font-mono text-[10px] text-fg-dim">[{r.embeddingModel}]</span>
                  )}
                </li>
              ))}
            </ul>
            {signal.regimeNote && (
              <p className="mt-1 text-xs text-fg-dim italic">{signal.regimeNote}</p>
            )}
          </div>
        )}

        {onBrief && !signal.brief && (
          <div>
            <Button
              variant="outline"
              size="sm"
              disabled={briefBusy}
              onClick={onBrief}
            >
              {briefBusy ? 'Writing analyst summary…' : 'Write analyst summary (AI)'}
            </Button>
          </div>
        )}
        {signal.brief && (
          <AiBriefBlock brief={signal.brief} context="analyst summary of this signal's pre-peak coverage" />
        )}

        {signal.followed && signal.followed.length > 0 && (
          <div data-tour="aftermath" className="space-y-2">
            <p className="text-xs text-fg-dim">
              Observed in past cases — never a forecast. Realized prices only; nothing here
              predicts this peak. This is not investment advice.
            </p>
            {signal.followedSummary && (signal.followedSummary.casesAtHorizon ?? 0) > 0 && (
              <div className="space-y-1 text-sm">
                <p>
                  Across {signal.followedSummary.casesAtHorizon} historical case(s) with a full +
                  {signal.followedSummary.horizonTradingDays ?? 5} trading-day horizon: median raw
                  move {formatSignedPct(signal.followedSummary.medianHorizonMovePct)}; observed raw
                  range {formatSignedPct(signal.followedSummary.horizonObservedLowPct)} to{' '}
                  {formatSignedPct(signal.followedSummary.horizonObservedHighPct)}.
                </p>
                <p className="text-xs text-fg-dim">
                  Benchmark adjustment: {adjustmentLabel(signal.followedSummary.adjustmentStatus)} ·
                  market benchmark {signal.followedSummary.marketBenchmark ?? 'SPY'}
                  {signal.followedSummary.sectorBenchmarks && signal.followedSummary.sectorBenchmarks.length > 0
                    ? ` · sector ${signal.followedSummary.sectorBenchmarks.join(', ')}`
                    : ''}
                  .
                  {signal.followedSummary.medianMarketAdjustedPct != null
                    ? ` Market-adjusted median ${formatSignedPct(signal.followedSummary.medianMarketAdjustedPct)} (n=${signal.followedSummary.casesMarketAdjusted}).`
                    : ''}
                  {signal.followedSummary.medianSectorAdjustedPct != null
                    ? ` Sector-adjusted median ${formatSignedPct(signal.followedSummary.medianSectorAdjustedPct)} (n=${signal.followedSummary.casesSectorAdjusted}).`
                    : ''}
                  {signal.followedSummary.medianMarketModelArPct != null
                    ? ` Market-model abnormal median ${formatSignedPct(signal.followedSummary.medianMarketModelArPct)} (n=${signal.followedSummary.casesMarketModel}; median beta ${signal.followedSummary.medianBeta?.toFixed(2) ?? '—'}, R² ${signal.followedSummary.medianR2?.toFixed(2) ?? '—'}, SE(beta) ${signal.followedSummary.medianBetaStandardError?.toFixed(2) ?? '—'}).`
                    : ''}
                  {' '}Each median covers only the n stated beside it.
                </p>
                {signal.followedSummary.adjustmentNote && (
                  <p className="text-xs text-fg-dim">{signal.followedSummary.adjustmentNote}</p>
                )}
                {signal.followedSummary.casesWithReaction > 0 && (
                  <p className="text-xs text-fg-dim">
                    Secondary, variable window (first→last recorded close; not comparable across
                    cases): median {formatSignedPct(signal.followedSummary.medianMovePct)} over{' '}
                    {signal.followedSummary.casesWithReaction} case(s), range{' '}
                    {formatSignedPct(signal.followedSummary.observedLowPct)} to{' '}
                    {formatSignedPct(signal.followedSummary.observedHighPct)}.
                  </p>
                )}
              </div>
            )}
            {signal.followedSummary &&
              (signal.followedSummary.casesAtHorizon ?? 0) === 0 &&
              signal.followedSummary.casesWithReaction > 0 && (
                <p className="text-sm">
                  No case has a full +{signal.followedSummary.horizonTradingDays ?? 5} trading-day
                  horizon; the variable-window median is{' '}
                  {formatSignedPct(signal.followedSummary.medianMovePct)} over{' '}
                  {signal.followedSummary.casesWithReaction} case(s). Incomplete cases are never
                  padded.
                </p>
              )}
            <div>
              <Button
                variant="outline"
                size="sm"
                onClick={() => setFollowedOpen((v) => !v)}
                aria-expanded={followedOpen}
              >
                {followedOpen
                  ? 'Hide supporting cases'
                  : `Show supporting cases & aftermath (${signal.followed.length})`}
              </Button>
            </div>
            {followedOpen && (
              <ul className="space-y-1 text-sm">
                {signal.followed.map((f) => (
                  <li key={f.caseId} className="font-mono text-xs">
                    <Link
                      to={`/moves?symbol=${encodeURIComponent(f.symbol)}&date=${f.peakDate}&newsSource=${f.newsSource || newsSource}`}
                      className="underline decoration-dotted underline-offset-2 hover:text-fg"
                      title={`Open the full ${f.symbol} ${f.peakDate} investigation${f.newsSource ? ` (${newsSourceLabel(f.newsSource)})` : ''}`}
                    >
                      {f.symbol} {f.peakDate}
                      {f.newsSource ? ` [${newsSourceLabel(f.newsSource)}]` : ''}
                    </Link>
                    :{' '}
                    {f.reaction.length > 0
                      ? f.reaction.map((r) => `${fmtDate(r.date)} ${fmtMoney(r.close)}`).join(' · ')
                      : 'no reaction data'}
                  </li>
                ))}
              </ul>
            )}
          </div>
        )}
      </CardContent>
    </Card>
  );
}
