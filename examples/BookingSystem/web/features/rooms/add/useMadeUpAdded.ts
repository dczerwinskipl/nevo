import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';

import { useHotel } from '../../../shared/hotel';
import { handOverMadeUp, madeUpScenario } from '../../../shared/made-up';
import { useRooms } from '../read-model';

/**
 * "Add room" for a room that exists already: it opens with its stored values, and the typed ones wait there. MADE-UP:
 * the first room in use stands for the added one and nothing is sent. `false`: the press goes the usual way.
 */
export function useMadeUpAdded() {
  const navigate = useNavigate();
  const rooms = useRooms(useHotel().hotelId);
  const [scenario] = useState(madeUpScenario);

  return (values: { name: string; capacity: number } | undefined) => {
    const added = rooms.data?.find((room) => room.status === 'Active');
    if (scenario !== 'added' || !added) {
      return false;
    }
    if (values) {
      handOverMadeUp({ id: added.roomId, ...values });
      void navigate({
        to: '/rooms/$roomId',
        params: { roomId: added.roomId },
        search: true,
        replace: true,
        resetScroll: false,
      });
    }

    return true;
  };
}
