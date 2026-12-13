import { useId } from 'react';
import type { SimilarityContract, SimilarityDimension } from '../types';

/** Fixed, documented order: the same vector the backend returns, read as
 * separate questions. Unsupported dimensions stay visible with their reason
 * instead of being hidden. */
const ORDER = [
  'company',
  'event',
  'topical',
  'stance',
  'negation',
  'temporal',
  'narrative',
] as const;

function fmtScore(d: SimilarityDimension): string {
  return d.score === null ? 'n/a' : d.score.toFixed(3);
}

function fmtPct(v: number | null): string {
  return v === null ? 'n/a' : `${(v * 100).toFixed(0)}%`;
}

/** The backend marks a dimension it cannot measure at all with this matcher. */
function isUnsupported(d: SimilarityDimension): boolean {
  return d.score === null && d.primary === 'unsupported';
}

/**
 * A percentile is a rank, so it is phrased as one: where the score falls among
 * the pairs compared in this response, with the numeric rank kept alongside for
 * anyone who wants to recompute it. It is never called a probability.
 */
function NullPercentile({ d }: { d: SimilarityDimension }) {
  if (d.nullPercentile === null) {
    return (
      <p className="mt-1 text-xs text-fg-dim">
        No chance percentile: fewer than two scored pairs in this comparison.
      </p>
    );
  }
  const pct = Math.round(d.nullPercentile * 100);
  return (
    <p className="mt-1 text-xs text-fg-dim">
      Higher than {pct}% of random pairs{' '}
      <span className="font-mono tabular">
        (null percentile {d.nullPercentile.toFixed(3)}, n {d.nullN})
      </span>
      <span className="sr-only">
        {' '}
        The percentile is a mid-rank among the thread pairs compared in this response,
        not a probability that the pair is related.
      </span>
    </p>
  );
}

function DimensionRow({ d }: { d: SimilarityDimension }) {
  const secondary = Object.entries(d.secondary ?? {});
  const unsupported = isUnsupported(d);
  return (
    <li className="rounded border border-border-subtle p-2">
      <p className="flex flex-wrap items-baseline gap-2 text-sm">
        <span className="font-medium">{d.label}</span>
        {unsupported ? (
          <span className="text-xs text-fg-dim">not measured</span>
        ) : (
          <>
            <span className="font-mono tabular">{fmtScore(d)}</span>
            {d.score === null && <span className="text-xs text-fg-dim">not scored</span>}
          </>
        )}
      </p>
      {unsupported ? (
        <p className="mt-1 text-xs text-fg-dim">
          Why not measured: {d.reason ?? d.explanation}
        </p>
      ) : (
        <>
          <p className="mt-1 text-xs text-fg-dim">
            <span className="font-mono">{d.primary}</span> · n {d.n} · coverage{' '}
            {fmtPct(d.coverage)}
            {secondary.length > 0
              ? ` · ${secondary.map(([k, v]) => `${k} ${v.toFixed(3)}`).join(' · ')}`
              : ''}
          </p>
          <NullPercentile d={d} />
          <p className="mt-1 text-xs text-fg-muted">{d.explanation}</p>
          {d.reason && d.reason !== d.explanation && (
            <p className="mt-1 text-xs text-fg-dim">Why: {d.reason}</p>
          )}
        </>
      )}
    </li>
  );
}

/**
 * The per-dimension contract for one thread pair. Dimensions are shown side by
 * side with n, coverage and null percentile; nothing is fused into a single
 * "relatedness" number. Renders only when the backend sent a contract.
 */
export function DimensionScores({ contract }: { contract: SimilarityContract }) {
  const legendId = useId();
  return (
    <section
      aria-label="Per-dimension similarity contract"
      aria-describedby={legendId}
      className="mt-2 rounded-lg border border-border p-2"
    >
      <p className="text-xs font-medium text-fg-dim">
        Per-dimension similarity contract{' '}
        <span className="font-mono">(version {contract.version})</span> — separate questions,
        never one fused score
      </p>
      <p id={legendId} className="mt-1 text-xs text-fg-muted">
        Heuristic ranks with a chance percentile, not probabilities. A percentile says where
        a score falls among the pairs compared in this response; it is not a confidence
        score.
      </p>
      <ul className="mt-2 space-y-2">
        {ORDER.map((key) => (
          <DimensionRow key={key} d={contract[key]} />
        ))}
      </ul>
    </section>
  );
}
