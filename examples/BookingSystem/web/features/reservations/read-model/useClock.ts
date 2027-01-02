import { useEffect, useState } from 'react';

/** The present moment, told anew every second until `until` has passed. */
export function useClock(until: number | undefined) {
  const [now, setNow] = useState(() => Date.now());
  const running = until !== undefined && until > now;

  useEffect(() => {
    if (!running) {
      return;
    }
    const timer = setInterval(() => setNow(Date.now()), 1000);

    return () => clearInterval(timer);
  }, [running, until]);

  return now;
}
