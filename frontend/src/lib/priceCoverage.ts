import { fmtDate } from './format';

/** Trading days (weekdays) strictly after `from` up to and including `to`.
 *  Exchange holidays are not modelled, so this is a lower bound. */
export function tradingDaysBetween(from: string, to: string): number {
  const start = new Date(`${from}T00:00:00Z`);
  const end = new Date(`${to}T00:00:00Z`);
  if (Number.isNaN(start.getTime()) || Number.isNaN(end.getTime()) || end <= start) return 0;
  let days = 0;
  const cursor = new Date(start);
  while (cursor < end) {
    cursor.setUTCDate(cursor.getUTCDate() + 1);
    const dow = cursor.getUTCDay();
    if (dow !== 0 && dow !== 6) days++;
  }
  return days;
}

/** Warn when the latest stored close is far from the requested date, so an
 *  old price is never silently presented as the decision-day price. */
export function stalePriceWarning(
  latest: string | null | undefined,
  requested: string,
  maxGapTradingDays = 5,
): string | null {
  if (!latest) return null;
  const gap = tradingDaysBetween(latest, requested);
  if (gap <= maxGapTradingDays) return null;
  return `Prices are only available through ${fmtDate(latest)} - ${gap} trading days before ${fmtDate(requested)}. This is not the price on the selected date.`;
}
