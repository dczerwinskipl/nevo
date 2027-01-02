import { useCallback, useState } from 'react';

const REMEMBERED = 'nevo-booking.hotel';

/**
 * Which hotel the user works in, the only place that knows it. Who gets it asks, in this order: the one that is open,
 * while it may be chosen, then the one the browser remembers, then the first by name. Only the user changes it.
 */
export function useChosenHotel() {
  const [remembered, setRemembered] = useState(() => localStorage.getItem(REMEMBERED));
  const [opened, setOpened] = useState<{ hotelId?: string }>();
  /** The application shows its places, with this hotel. */
  const open = useCallback(
    (hotelId: string | undefined) => setOpened((was) => (was && was.hotelId === hotelId ? was : { hotelId })),
    [],
  );

  return {
    preferred: [opened?.hotelId, remembered],
    isOpen: opened !== undefined,
    open,
    choose: (hotelId: string) => {
      localStorage.setItem(REMEMBERED, hotelId);
      setRemembered(hotelId);
      setOpened({ hotelId });
    },
  };
}
