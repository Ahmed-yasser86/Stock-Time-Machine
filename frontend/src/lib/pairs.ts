import type { CrossThreadPair } from '../types';

export interface ThreadPairGroups {
  related: CrossThreadPair[];
  provisional: CrossThreadPair[];
}

/**
 * Split cross-company thread pairs by the depth of both threads. A pair
 * touching a singleton thread has no cross-thread mean distinct from its one
 * article pair, so it can only ever be a provisional lead; pairs whose
 * threads both hold at least two articles are the ranked relationships.
 * Input order is preserved inside each group.
 */
export function groupThreadPairs(pairs: CrossThreadPair[]): ThreadPairGroups {
  const related: CrossThreadPair[] = [];
  const provisional: CrossThreadPair[] = [];
  for (const pair of pairs) {
    if (pair.aMembers.length > 1 && pair.bMembers.length > 1) related.push(pair);
    else provisional.push(pair);
  }
  return { related, provisional };
}
