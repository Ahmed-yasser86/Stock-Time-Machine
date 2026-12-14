import { describe, expect, it } from 'vitest';
import { normalizeSource } from './newsSource';

describe('normalizeSource', () => {
  it('keeps the supported explicit sources', () => {
    expect(normalizeSource('alphavantage')).toBe('alphavantage');
    expect(normalizeSource('marketaux')).toBe('marketaux');
    expect(normalizeSource('gdelt-cloud')).toBe('gdelt-cloud');
  });

  it('never selects the keyless public GDELT API', () => {
    expect(normalizeSource('gdelt')).toBe('gdelt-cloud');
    expect(normalizeSource(null)).toBe('gdelt-cloud');
    expect(normalizeSource('bogus')).toBe('gdelt-cloud');
  });
});
