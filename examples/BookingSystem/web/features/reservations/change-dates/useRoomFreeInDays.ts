import type { CalendarDate } from '@internationalized/date';

import { isForbidden } from '../../../shared/api/refusal';
import { useHotel } from '../../../shared/hotel';
import { useFreeRooms, useRooms } from '../../rooms/read-model';
import type { StayDays } from '../calendar/choiceOf';
import type { Reservation } from '../read-model';

/**
 * Checks whether the room of the reservation is free in the chosen days. Only a complete choice asks Availability;
 * the calendar's estimate cannot make the room free.
 */
export function useRoomFreeInDays(row: Reservation, days: StayDays | null, pending: CalendarDate | null) {
  const { hotelId, may } = useHotel();
  const room = useRooms(may('rooms.read') !== false ? hotelId : undefined).data?.find(
    (one) => one.roomId === row.roomId,
  );
  const mayCheck = may('availability.read') !== false;
  const period = { start: days?.arrival.toString() ?? '', end: days?.departure.toString() ?? '' };
  const check = useFreeRooms(days && !pending && mayCheck ? hotelId : undefined, period);
  const checkForbidden = !mayCheck || isForbidden(check.error);
  const inactive = room?.status === 'Inactive';
  const free = !inactive && check.data?.some((one) => one.roomId === row.roomId) === true;

  return { inactive, check, checkForbidden, free };
}
