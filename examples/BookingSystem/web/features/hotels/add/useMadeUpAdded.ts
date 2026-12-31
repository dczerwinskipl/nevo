import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';

import { useHotel } from '../../../shared/hotel';
import { handOverMadeUp, madeUpScenario } from '../../../shared/made-up';

/**
 * "Add hotel" for a hotel that exists already: it opens with its stored name, and the typed one waits there. MADE-UP:
 * the first hotel with a name stands for the added one and nothing is sent. `false`: the press goes the usual way.
 */
export function useMadeUpAdded() {
  const navigate = useNavigate();
  const { managed } = useHotel();
  const [scenario] = useState(madeUpScenario);

  return (name: string | undefined) => {
    const added = managed.find((hotel) => hotel.name !== undefined);
    if (scenario !== 'added' || !added) {
      return false;
    }
    if (name !== undefined) {
      handOverMadeUp({ id: added.hotelId, name });
      void navigate({
        to: '/hotels/$hotelId',
        params: { hotelId: added.hotelId },
        search: true,
        replace: true,
        resetScroll: false,
      });
    }

    return true;
  };
}
