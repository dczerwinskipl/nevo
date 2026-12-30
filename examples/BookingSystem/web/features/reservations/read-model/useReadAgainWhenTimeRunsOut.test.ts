// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, renderHook } from '@testing-library/react';
import { createElement, type ReactNode } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

import { useReadAgainWhenTimeRunsOut } from './useReadAgainWhenTimeRunsOut';

const START = Date.parse('2027-01-05T12:00:00Z');

beforeEach(() => vi.useFakeTimers({ now: START }));
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

/** The seconds after the start at which the reservations are read again, while the answers change nothing. */
function readsOf(deadlines: number[], seconds: number) {
  const queries = new QueryClient();
  const at: number[] = [];
  vi.spyOn(queries, 'invalidateQueries').mockImplementation(async () => {
    at.push((Date.now() - START) / 1000);
  });
  renderHook(() => useReadAgainWhenTimeRunsOut('h', deadlines.map((one) => START + one * 1000)), {
    wrapper: ({ children }: { children: ReactNode }) => createElement(QueryClientProvider, { client: queries }, children),
  });
  for (let second = 0; second < seconds; second++) {
    act(() => void vi.advanceTimersByTime(1000));
  }

  return at;
}

it('reads at each end and a few times after it, although no answer changes anything, and then stops', () => {
  expect(readsOf([9, 30], 600)).toEqual([9, 11, 19, 30, 32, 40, 69, 90]);
});

it('does not read for a time that ran out long ago', () => {
  expect(readsOf([-3600], 600)).toEqual([]);
});

it('reads once for everything that ran out during a pause, and keeps what comes later', () => {
  const queries = new QueryClient();
  const read = vi.spyOn(queries, 'invalidateQueries').mockResolvedValue();
  renderHook(() => useReadAgainWhenTimeRunsOut('h', [9, 20, 45, 100, 3600].map((end) => START + end * 1000)), {
    wrapper: ({ children }: { children: ReactNode }) => createElement(QueryClientProvider, { client: queries }, children),
  });

  // The computer slept: the clock moves on and no timer has run.
  vi.setSystemTime(START + 25 * 60_000);
  act(() => void vi.advanceTimersByTime(9000));
  act(() => void vi.advanceTimersByTime(60_000));
  expect(read).toHaveBeenCalledTimes(1);

  act(() => void vi.advanceTimersByTime(3600_000));
  expect(read.mock.calls.length).toBeGreaterThan(1);
});
