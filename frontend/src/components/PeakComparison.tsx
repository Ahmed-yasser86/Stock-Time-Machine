import type { HypePeak, HypeSignal } from '../types';
import { diffPeaks } from '../lib/hypeDiff';
import { adjustmentLabel } from '../lib/hypeLabels';
import { Badge } from './ui/badge';
import { Card, CardContent, CardHeader, CardTitle } from './ui/card';

function SideSummary({ label, peak }: { label: 'A' | 'B'; peak: HypePeak }) {
  const resemblance = peak.signals.flatMap((s) => s.resemblance ?? []);
  const aftermath = peak.signals.flatMap((s) => (s.followedSummary ? [s.followedSummary] : []));
  return (
    <div className="rounded-lg border border-border p-3">
      <p className="font-mono text-sm">
        {label} · {peak.peakDate}
      </p>
      <p className="text-xs text-fg-dim">
        peak-day return {peak.dailyReturnPct > 0 ? '+' : ''}
        {peak.dailyReturnPct.toFixed(2)}% · detection score {peak.score.toFixed(3)} of 1.00 ·{' '}
        {peak.completeness} data
      </p>
      {peak.flags.length > 0 && (
        <div className="mt-1 flex flex-wrap gap-1">
          {peak.flags.map((f) => (
            <Badge key={f} variant="secondary" className="font-mono">
              {f}
            </Badge>
          ))}
        </div>
      )}
      <p className="mt-2 text-xs text-fg-dim">
        Vector-derived resemblance: {resemblance.length} hit(s)
        {resemblance.length > 0
          ? ` (${resemblance.map((r) => (r.bestMatch ?? r.similarity).toFixed(3)).join(', ')} cosine, 0–1)`
          : ''}
        .
      </p>
      <p className="text-xs text-fg-dim">
        Aftermath attached to {aftermath.length} signal(s)
        {aftermath.length > 0
          ? ` · ${aftermath.reduce((n, s) => n + s.casesWithReaction, 0)} case reaction(s) summed across them (not unique cases)`
          : ''}
        . Realized outcomes only, never a forecast.
      </p>
    </div>
  );
}

function EvidenceColumn({ label, signal }: { label: 'A' | 'B'; signal: HypeSignal }) {
  return (
    <div className="text-xs">
      <p className="text-fg-dim">
        {label} · {signal.trigger}
      </p>
      <ul className="mt-1 list-disc space-y-1 pl-4">
        {signal.triggerEvidence.map((e, i) => (
          <li key={i}>
            {e.text}
            {e.threadSize > 0 ? ` · ${e.threadSize} article(s)` : ''}
          </li>
        ))}
      </ul>
      {signal.followedSummary && (signal.followedSummary.casesAtHorizon ?? 0) > 0 && (
        <p className="mt-1 text-fg-dim">
          Aftermath at +{signal.followedSummary.horizonTradingDays ?? 5} trading days: median raw move{' '}
          {signal.followedSummary.medianHorizonMovePct === null ||
          signal.followedSummary.medianHorizonMovePct === undefined
            ? '—'
            : `${signal.followedSummary.medianHorizonMovePct.toFixed(2)}%`}{' '}
          over {signal.followedSummary.casesAtHorizon} historical case(s) ·{' '}
          {adjustmentLabel(signal.followedSummary.adjustmentStatus)} vs{' '}
          {signal.followedSummary.marketBenchmark ?? 'SPY'}.
        </p>
      )}
      {signal.followedSummary && (signal.followedSummary.casesAtHorizon ?? 0) === 0 &&
        signal.followedSummary.casesWithReaction > 0 && (
          <p className="mt-1 text-fg-dim">
            No full horizon; variable-window median{' '}
            {signal.followedSummary.medianMovePct === null
              ? '—'
              : `${signal.followedSummary.medianMovePct.toFixed(2)}%`}{' '}
            over {signal.followedSummary.casesWithReaction} case(s).
          </p>
        )}
    </div>
  );
}

/**
 * Two frozen cases from the same window, side by side. The diff key is the
 * signal id; each row quotes both sides' evidence rather than merging them,
 * and the vector-derived resemblance plus realized aftermath are reported per
 * side so a shared trigger never implies a shared outcome.
 */
export function PeakComparison({ a, b }: { a: HypePeak; b: HypePeak }) {
  const rows = diffPeaks(a, b);
  const shared = rows.filter((r) => r.status === 'both').length;
  const onlyA = rows.filter((r) => r.status === 'only-a').length;
  const onlyB = rows.filter((r) => r.status === 'only-b').length;

  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-base">Compare two cases</CardTitle>
        <p className="text-xs text-fg-dim">
          Two frozen peaks from this window. {shared} shared signal(s) · {onlyA} only A ·{' '}
          {onlyB} only B. Evidence is quoted per side, never pooled; aftermath is what
          happened in past cases, not a forecast for either peak.
        </p>
      </CardHeader>
      <CardContent className="space-y-3">
        <div className="grid gap-3 sm:grid-cols-2">
          <SideSummary label="A" peak={a} />
          <SideSummary label="B" peak={b} />
        </div>
        {rows.length === 0 ? (
          <p className="text-sm text-fg-muted">Neither case fired a known signal.</p>
        ) : (
          <ul className="space-y-2">
            {rows.map((row) => (
              <li key={row.id} className="rounded-lg border border-border p-3 text-sm">
                <p className="flex flex-wrap items-center gap-2">
                  <Badge variant={row.status === 'both' ? 'secondary' : 'outline'}>
                    {row.status === 'both' ? 'both' : row.status === 'only-a' ? 'only A' : 'only B'}
                  </Badge>
                  <span className="font-mono text-xs">{row.id}</span>
                  <span className="font-medium">{row.name}</span>
                </p>
                <div className="mt-1 grid gap-2 sm:grid-cols-2">
                  {row.a ? (
                    <EvidenceColumn label="A" signal={row.a} />
                  ) : (
                    <p className="text-xs text-fg-dim">Not fired in A.</p>
                  )}
                  {row.b ? (
                    <EvidenceColumn label="B" signal={row.b} />
                  ) : (
                    <p className="text-xs text-fg-dim">Not fired in B.</p>
                  )}
                </div>
              </li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  );
}
