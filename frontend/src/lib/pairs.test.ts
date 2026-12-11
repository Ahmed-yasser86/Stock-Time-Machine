import { describe, expect, it } from 'vitest';
import { groupThreadPairs } from './pairs';
import type { CrossThreadPair } from '../types';

function pair(aSize: number, bSize: number, similarity: number): CrossThreadPair {
  const members = (symbol: string, size: number) =>
    Array.from({ length: size }, (_, i) => ({
      id: `${symbol}-${i}`,
      title: `${symbol} article ${i}`,
      url: `https://example.com/${symbol}/${i}`,
    }));
  return {
    aSymbol: 'AAA',
    aTitle: 'Alpha thread',
    bSymbol: 'BBB',
    bTitle: 'Beta thread',
    similarity,
    meanSimilarity: similarity,
    cohesionA: aSize > 1 ? 0.9 : null,
    cohesionB: bSize > 1 ? 0.9 : null,
    sharedTerms: [],
    aMembers: members('a', aSize),
    bMembers: members('b', bSize),
    pValue: 0.5,
    adjustedPValue: 0.5,
    significant: false,
  };
}

describe('groupThreadPairs', () => {
  it('keeps pairs with two multi-article threads in the related group', () => {
    const groups = groupThreadPairs([pair(2, 3, 0.8), pair(4, 2, 0.75)]);

    expect(groups.related).toHaveLength(2);
    expect(groups.provisional).toHaveLength(0);
  });

  it('moves any pair touching a singleton thread to the provisional group', () => {
    const groups = groupThreadPairs([pair(1, 3, 0.98), pair(2, 2, 0.8), pair(3, 1, 0.9)]);

    expect(groups.related.map((p) => p.similarity)).toEqual([0.8]);
    expect(groups.provisional.map((p) => p.similarity)).toEqual([0.98, 0.9]);
  });

  it('preserves the incoming order inside each group', () => {
    const groups = groupThreadPairs([pair(2, 2, 0.7), pair(2, 2, 0.9)]);

    expect(groups.related.map((p) => p.similarity)).toEqual([0.7, 0.9]);
  });
});
