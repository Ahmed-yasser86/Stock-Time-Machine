import type { HypePeak, HypeSignal } from '../types';

export type SignalDiffStatus = 'both' | 'only-a' | 'only-b';

export interface SignalDiffRow {
  id: string;
  name: string;
  status: SignalDiffStatus;
  a: HypeSignal | null;
  b: HypeSignal | null;
}

/**
 * Diff two frozen peaks by signal id. A's order is kept for every signal it
 * fired (shared or A-only), then B-only signals follow in B's order, so the
 * comparison never re-sorts evidence the API already ranked.
 */
export function diffPeaks(a: HypePeak, b: HypePeak): SignalDiffRow[] {
  const bById = new Map(b.signals.map((s) => [s.id, s]));
  const aIds = new Set(a.signals.map((s) => s.id));
  const rows: SignalDiffRow[] = a.signals.map((s) => {
    const other = bById.get(s.id) ?? null;
    return {
      id: s.id,
      name: s.name,
      status: other ? 'both' : 'only-a',
      a: s,
      b: other,
    };
  });
  for (const s of b.signals) {
    if (aIds.has(s.id)) continue;
    rows.push({ id: s.id, name: s.name, status: 'only-b', a: null, b: s });
  }
  return rows;
}
