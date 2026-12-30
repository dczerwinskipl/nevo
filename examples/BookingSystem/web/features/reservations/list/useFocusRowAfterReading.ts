import { useEffect, useRef } from 'react';

import type { Reservation } from '../read-model';

/**
 * Keeps the keyboard in the list when a button that asked for a reading goes away or cannot be used meanwhile: to the row
 * at `index`, the first one that the reading was to bring, and back to the button when it brought nothing.
 */
export function useFocusRowAfterReading(rows: readonly Reservation[] | undefined, reading: boolean) {
  const asked = useRef<{ index: number; count: number; button: HTMLElement; started: boolean } | null>(null);

  useEffect(() => {
    const wanted = asked.current;
    if (!wanted) {
      return;
    }
    const grown = (rows?.length ?? 0) > wanted.count;
    if (reading || !(wanted.started || grown)) {
      wanted.started ||= reading;

      return;
    }
    asked.current = null;
    const { activeElement } = document;
    if (activeElement && activeElement !== document.body && activeElement !== wanted.button) {
      return;
    }
    const row = grown || !wanted.button.isConnected ? rows?.[wanted.index] : undefined;
    const target = row
      ? document.querySelector<HTMLElement>(`[data-focus-key="${CSS.escape(row.reservationId)}"] button`)
      : wanted.button;
    target?.focus({ preventScroll: true });
  }, [reading, rows]);

  return (index: number, button: HTMLElement) => {
    asked.current = { index, count: rows?.length ?? 0, button, started: false };
  };
}
