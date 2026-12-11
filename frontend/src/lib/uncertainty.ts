import type { UncertaintyComponent } from '../types';

export interface UncertaintyRow {
  component: UncertaintyComponent;
  /**
   * Share of the score basis after renormalizing over available components.
   * Zero when the component is excluded (status "unavailable").
   */
  effectiveWeight: number;
  /** Points this component contributes to the 0–100 score. */
  points: number;
  excluded: boolean;
}

export interface UncertaintyBreakdown {
  rows: UncertaintyRow[];
  /** Sum of nominal weights that actually entered the score. */
  weightSum: number;
  /** Sum of row points; equals the API score up to its one-decimal rounding. */
  totalPoints: number;
  unavailableCount: number;
}

/**
 * The API returns nominal component weights plus the renormalized score
 * (sum(w·v)/sum(w) over components that are not "unavailable"). Showing
 * `weight × value` alone is misleading when a component is missing, because
 * the nominal weights no longer add up to the score's basis. This derives the
 * effective share and the point contribution for each row so the displayed
 * arithmetic sums to the displayed score.
 */
export function breakdownUncertainty(components: UncertaintyComponent[]): UncertaintyBreakdown {
  const available = components.filter((c) => c.status !== 'unavailable');
  const weightSum = available.reduce((n, c) => n + c.weight, 0);
  const rows = components.map((component): UncertaintyRow => {
    const excluded = component.status === 'unavailable';
    const effectiveWeight = excluded || weightSum === 0 ? 0 : component.weight / weightSum;
    return {
      component,
      effectiveWeight,
      points: effectiveWeight * component.value * 100,
      excluded,
    };
  });
  return {
    rows,
    weightSum,
    totalPoints: rows.reduce((n, r) => n + r.points, 0),
    unavailableCount: components.length - available.length,
  };
}
