import { useEffect, useState } from 'react';

/** The present moment, told anew every second until `until` has passed. */
export function useClock(until: number | undefined) {
  const [, setTick] = useState(0);
  const now = Date.now();
  const running = until !== undefined && until > now;

  useEffect(() => {
    if (!running) {
      return;
    }
    const timer = setInterval(() => setTick((tick) => tick + 1), 1000);

    return () => clearInterval(timer);
  }, [running, until]);

  return now;
}
