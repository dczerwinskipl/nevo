import { useQueryClient } from '@tanstack/react-query';

import { useHotel } from '../../../shared/hotel';
import { freeRoomsKey, useFreeRooms } from '../../rooms/read-model';
import { confirmByOf, useReadAgainWhenTimeRunsOut, type Reservation } from '../read-model';
import { needsFreeRoom, type PanelFacts } from './panelState';
import { roomFreeOf } from './roomFree';

/**
 * Whether the room of a hold that ran out is still free in its days. `expiredAt`: when the server said that the time is
 * over, if it did.
 */
export function useRoomStillFree(
  reservation: Reservation,
  {
    now,
    today,
    outOfUse,
    refused,
    expiredAt,
  }: Pick<PanelFacts, 'now' | 'today'> & { outOfUse: boolean; refused: boolean; expiredAt: number | undefined },
) {
  const { hotelId, may } = useHotel();
  const queries = useQueryClient();
  const confirmBy = confirmByOf(reservation);
  useReadAgainWhenTimeRunsOut(hotelId, [confirmBy, expiredAt], () => {
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
  });

  const mayCheck = may('availability.read') !== false;
  const proposed = reservation.proposal;
  // For an expired proposal on a room out of use, "Choose new dates" cannot be used anyway; no check is needed.
  const asks = needsFreeRoom(reservation, { now, today }) && mayCheck && !(proposed && outOfUse);
  const period = proposed
    ? { start: proposed.start, end: proposed.end }
    : { start: reservation.start, end: reservation.end };
  const freeRooms = useFreeRooms(asks ? hotelId : undefined, period);

  return {
    free:
      proposed && outOfUse
        ? 'yes'
        : roomFreeOf({
            refused,
            mayCheck,
            failed: freeRooms.isError,
            outOfUse: !proposed && outOfUse,
            listed: freeRooms.data?.some((one) => one.roomId === reservation.roomId),
            readAt: freeRooms.dataUpdatedAt,
            // The server may end a hold before our clock does. A later refusal never restarts the grace period.
            holdEndedAt: expiredAt === undefined ? confirmBy ?? 0 : Math.min(expiredAt, confirmBy ?? expiredAt),
          }),
    checkAgain: () => void freeRooms.refetch(),
  };
}
