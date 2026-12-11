/**
 * The API's aftermath adjustment status is a machine token. Spell out what
 * each means so "unreliable" is never read as a benchmark-adjusted figure and
 * "market-adjusted" is not mistaken for a market-model estimate.
 */
export function adjustmentLabel(status: string | undefined): string {
  switch (status) {
    case 'market-model':
      return 'market-model abnormal returns';
    case 'market-adjusted':
      return 'market-adjusted (beta not estimated)';
    case 'unreliable':
      return 'market model flagged unreliable';
    case 'unadjusted':
      return 'unadjusted (raw returns)';
    default:
      return status ?? 'unadjusted (raw returns)';
  }
}
