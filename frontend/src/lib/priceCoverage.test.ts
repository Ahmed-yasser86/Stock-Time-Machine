import { describe, expect, it } from 'vitest';
import { stalePriceWarning, tradingDaysBetween } from './priceCoverage';

describe('tradingDaysBetween', () => {
  it('counts weekdays only', () => {
    // Fri 2026-07-10 -> Fri 2026-07-17: Mon..Fri = 5 trading days.
    expect(tradingDaysBetween('2026-07-10', '2026-07-17')).toBe(5);
  });

  it('is zero for the same day, weekends and reversed ranges', () => {
    expect(tradingDaysBetween('2026-07-10', '2026-07-10')).toBe(0);
    expect(tradingDaysBetween('2026-07-10', '2026-07-11')).toBe(0); // Saturday
    expect(tradingDaysBetween('2026-07-11', '2026-07-12')).toBe(0); // weekend only
    expect(tradingDaysBetween('2026-07-17', '2026-07-10')).toBe(0);
  });
});

describe('stalePriceWarning', () => {
  it('stays silent within the trading-day tolerance', () => {
    expect(stalePriceWarning('2026-12-01', '2026-12-04')).toBeNull();
  });

  it('warns when the latest close is far from the requested date', () => {
    const warning = stalePriceWarning('2026-07-10', '2026-12-04');
    expect(warning).toContain('only available through July 10, 2026');
    expect(warning).toContain('not the price on the selected date');
  });

  it('stays silent without a latest bar', () => {
    expect(stalePriceWarning(null, '2026-12-04')).toBeNull();
  });
});
