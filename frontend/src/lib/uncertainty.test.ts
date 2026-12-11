import { describe, expect, it } from 'vitest';
import { breakdownUncertainty } from './uncertainty';
import type { UncertaintyComponent } from '../types';

const component = (
  name: string,
  weight: number,
  value: number,
  status = 'measured',
): UncertaintyComponent => ({ name, weight, value, status, detail: '' });

describe('breakdownUncertainty', () => {
  it('keeps nominal weights when every component is available', () => {
    const result = breakdownUncertainty([
      component('coverage', 0.35, 0.2),
      component('conflict', 0.35, 0.4),
      component('instability', 0.3, 0.6),
    ]);

    expect(result.weightSum).toBeCloseTo(1);
    expect(result.unavailableCount).toBe(0);
    expect(result.rows.map((r) => r.effectiveWeight)).toEqual([0.35, 0.35, 0.3]);
    expect(result.totalPoints).toBeCloseTo((0.35 * 0.2 + 0.35 * 0.4 + 0.3 * 0.6) * 100);
  });

  it('renormalizes over available components and excludes unavailable ones', () => {
    const result = breakdownUncertainty([
      component('coverage', 0.35, 0.5),
      component('conflict', 0.35, 0, 'unavailable'),
      component('instability', 0.3, 0.5),
    ]);

    expect(result.weightSum).toBeCloseTo(0.65);
    expect(result.unavailableCount).toBe(1);
    const [coverage, conflict, instability] = result.rows;
    expect(coverage.effectiveWeight).toBeCloseTo(0.35 / 0.65);
    expect(conflict.excluded).toBe(true);
    expect(conflict.effectiveWeight).toBe(0);
    expect(conflict.points).toBe(0);
    expect(instability.effectiveWeight).toBeCloseTo(0.3 / 0.65);
    // Effective shares sum to 1 and points sum to the renormalized score.
    expect(result.rows.reduce((n, r) => n + r.effectiveWeight, 0)).toBeCloseTo(1);
    expect(result.totalPoints).toBeCloseTo(50);
  });

  it('degrades to zero shares when no component is available', () => {
    const result = breakdownUncertainty([
      component('coverage', 0.35, 0, 'unavailable'),
      component('conflict', 0.35, 0, 'unavailable'),
    ]);

    expect(result.weightSum).toBe(0);
    expect(result.rows.every((r) => r.effectiveWeight === 0 && r.points === 0)).toBe(true);
    expect(result.totalPoints).toBe(0);
  });
});
