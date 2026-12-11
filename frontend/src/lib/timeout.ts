export class PickTimeoutError extends Error {
  constructor(ms: number) {
    super(
      `No response after ${Math.round(ms / 1000)} s. The pick may still be running on the server; ` +
        `retry, or compare fewer companies.`,
    );
    this.name = 'PickTimeoutError';
  }
}

/**
 * Run a signal-aware request under a hard client-side deadline, composed with
 * an outer signal (React Query's per-query cancel signal). An outer abort wins
 * immediately; the deadline aborts the inner request and surfaces a
 * PickTimeoutError instead of a generic network failure, so the caller can
 * tell "took too long" from "unreachable" and skip an automatic retry.
 */
export async function withTimeout<T>(
  run: (signal: AbortSignal) => Promise<T>,
  outer: AbortSignal | undefined,
  ms: number,
): Promise<T> {
  const ctrl = new AbortController();
  let timedOut = false;
  const onOuterAbort = () => ctrl.abort();
  if (outer?.aborted) ctrl.abort();
  else outer?.addEventListener('abort', onOuterAbort, { once: true });
  const timer = setTimeout(() => {
    timedOut = true;
    ctrl.abort();
  }, ms);
  try {
    return await run(ctrl.signal);
  } catch (err) {
    if (timedOut) throw new PickTimeoutError(ms);
    throw err;
  } finally {
    clearTimeout(timer);
    outer?.removeEventListener('abort', onOuterAbort);
  }
}
