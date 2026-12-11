import { describe, expect, it } from 'vitest';
import { adjustmentLabel } from './hypeLabels';

describe('adjustmentLabel', () => {
  it('never presents an unreliable market model as an adjusted figure', () => {
    expect(adjustmentLabel('unreliable')).toBe('market model flagged unreliable');
  });

  it('distinguishes market-adjusted from market-model returns', () => {
    expect(adjustmentLabel('market-adjusted')).toContain('beta not estimated');
    expect(adjustmentLabel('market-model')).toBe('market-model abnormal returns');
  });

  it('labels raw returns explicitly and falls back to unadjusted', () => {
    expect(adjustmentLabel('unadjusted')).toBe('unadjusted (raw returns)');
    expect(adjustmentLabel(undefined)).toBe('unadjusted (raw returns)');
    expect(adjustmentLabel('something-new')).toBe('something-new');
  });
});
