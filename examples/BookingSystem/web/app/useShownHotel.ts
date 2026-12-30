import { useState } from 'react';

/**
 * The hotel an open panel said its content belongs to (`useContentHotel`). Changes to it, as if it had been chosen in
 * the navigation, and remembers for which address, so that the rights in that hotel decide who may open it.
 */
export function useShownHotel(pathname: string, chosen: string | undefined, choose: (hotelId: string) => void) {
  const [shown, setShown] = useState<{ pathname: string; hotelId: string }>();
  const reservation = (address: string) => /^\/reservations\/([^/]+)/.exec(address)?.[1];
  // Every step of the panel has the same reservation in its address.
  const here =
    shown && shown.hotelId === chosen && reservation(shown.pathname) === reservation(pathname) ? shown : undefined;

  return {
    reservation: here && reservation(pathname),
    byPanel: here !== undefined,
    showHotel: (hotelId: string) => {
      setShown({ pathname, hotelId });
      choose(hotelId);
    },
    forget: () => setShown(undefined),
  };
}
