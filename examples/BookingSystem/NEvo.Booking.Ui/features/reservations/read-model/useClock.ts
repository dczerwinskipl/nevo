import { useCallback, useSyncExternalStore } from 'react';

let cachedNow: number | undefined;

/**
 * Current timestamp cached for the duration of one synchronous render pass so `useSyncExternalStore`
 * never observes a tearing change between its two snapshot reads, while always reflecting the present moment.
 */
function readNow(): number {
  if (cachedNow === undefined) {
    cachedNow = Date.now();
    queueMicrotask(() => {
      cachedNow = undefined;
    });
  }

  return cachedNow;
}

/** The present moment, told anew every second until `until` has passed. */
export function useClock(until: number | undefined) {
  const subscribe = useCallback(
    (onStoreChange: () => void) => {
      if (until === undefined || until <= Date.now()) {
        return () => {};
      }
      const timer = setInterval(() => {
        cachedNow = undefined;
        onStoreChange();
        if (until <= Date.now()) {
          clearInterval(timer);
        }
      }, 1000);

      return () => clearInterval(timer);
    },
    [until],
  );

  return useSyncExternalStore(subscribe, readNow);
}
