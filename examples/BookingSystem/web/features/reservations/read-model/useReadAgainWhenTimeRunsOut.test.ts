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
