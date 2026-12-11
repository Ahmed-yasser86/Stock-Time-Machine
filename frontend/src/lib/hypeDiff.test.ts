import { describe, expect, it } from 'vitest';
import { diffPeaks } from './hypeDiff';
import type { HypePeak, HypeSignal } from '../types';

function signal(id: string, name: string): HypeSignal {
  return {
    id,
    name,
    trigger: `${name} trigger`,
    triggerEvidence: [{ text: `${name} evidence`, threadSize: 2, relevanceRate: 0.7, category: 'tech', categoryBasis: 'thread' }],
    supportingCases: [],
  };
}

function peak(date: string, signals: HypeSignal[]): HypePeak {
  return { peakDate: date, dailyReturnPct: 1.5, score: 0.8, flags: [], completeness: 'full', signals };
}

describe('diffPeaks', () => {
  it('marks shared, A-only and B-only signals by id', () => {
    const rows = diffPeaks(
      peak('2020-01-10', [signal('s1', 'One'), signal('s2', 'Two')]),
      peak('2020-02-10', [signal('s2', 'Two'), signal('s3', 'Three')]),
    );

    expect(rows.map((r) => [r.id, r.status])).toEqual([
      ['s1', 'only-a'],
      ['s2', 'both'],
      ['s3', 'only-b'],
    ]);
    expect(rows[1].a?.name).toBe('Two');
    expect(rows[1].b?.name).toBe('Two');
    expect(rows[0].b).toBeNull();
    expect(rows[2].a).toBeNull();
  });

  it('keeps A order first and appends B-only signals in B order', () => {
    const rows = diffPeaks(
      peak('2020-01-10', [signal('a2', 'A two'), signal('a1', 'A one')]),
      peak('2020-02-10', [signal('b2', 'B two'), signal('b1', 'B one')]),
    );

    expect(rows.map((r) => r.id)).toEqual(['a2', 'a1', 'b2', 'b1']);
  });

  it('returns an empty diff when neither peak fired a signal', () => {
    expect(diffPeaks(peak('2020-01-10', []), peak('2020-02-10', []))).toEqual([]);
  });
});
