import type { NewsSource } from '../types';

/**
 * Query-parameter normalizer. Only the explicitly supported sources survive;
 * anything else (including a legacy `gdelt` link) resolves to GDELT Cloud, the
 * authenticated source. The keyless public GDELT API is never selected.
 */
export function normalizeSource(raw: string | null | undefined): NewsSource {
  if (raw === 'alphavantage') return 'alphavantage';
  if (raw === 'marketaux') return 'marketaux';
  return 'gdelt-cloud';
}
