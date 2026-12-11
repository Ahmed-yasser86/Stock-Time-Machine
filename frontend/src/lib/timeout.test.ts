import { afterEach, describe, expect, it, vi } from 'vitest';
import { PickTimeoutError, withTimeout } from './timeout';

describe('withTimeout', () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it('returns the value when the request settles before the deadline', async () => {
    await expect(withTimeout(async () => 'ok', undefined, 1_000)).resolves.toBe('ok');
  });

  it('clears its deadline timer after success', async () => {
    vi.useFakeTimers();
    await withTimeout(async () => 'ok', undefined, 1_000);

    expect(vi.getTimerCount()).toBe(0);
  });

  it('aborts the request and rejects with PickTimeoutError at the deadline', async () => {
    vi.useFakeTimers();
    let inner: AbortSignal | undefined;
    const request = withTimeout(
      (signal) => {
        inner = signal;
        return new Promise<void>((_, reject) => {
          signal.addEventListener('abort', () => reject(new Error('aborted')));
        });
      },
      undefined,
      1_000,
    );
    const assertion = expect(request).rejects.toBeInstanceOf(PickTimeoutError);

    await vi.advanceTimersByTimeAsync(1_000);
    await assertion;

    expect(inner?.aborted).toBe(true);
  });

  it('propagates an outer abort without reporting a timeout', async () => {
    const outer = new AbortController();
    const request = withTimeout(
      (signal) =>
        new Promise<void>((_, reject) => {
          signal.addEventListener('abort', () => reject(new Error('cancelled')));
        }),
      outer.signal,
      60_000,
    );

    outer.abort();

    await expect(request).rejects.toThrow('cancelled');
  });
});
