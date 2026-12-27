import type { CalendarDate } from '@internationalized/date';
import { useState } from 'react';

import { useHotel } from '../../../shared/hotel';
import { useFreeRooms, useRooms } from '../../rooms/read-model';
import type { StayDays } from '../calendar/choiceOf';
import { takenNights } from '../details/takenNights';
import { useRoomReservations, type Reservation } from '../read-model';
import { useDatePreview } from './useDatePreview';

/** Only a complete choice asks for availability. The calendar's estimate cannot make the room free. */
export function useNewDates(row: Reservation) {
  const { hotelId, may } = useHotel();
  const rows = useRoomReservations(hotelId, row.roomId);
  const blocked = takenNights([{ ...row, status: 'Confirmed' }, ...(rows ?? [])], '', Date.now());
  const [days, choose] = useState<StayDays | null>(null);
  const [pending, setPending] = useState<CalendarDate | null>(null);
  const preview = useDatePreview(row);
  const room = useRooms(may('rooms.read') !== false ? hotelId : undefined).data?.find(
    (one) => one.roomId === row.roomId,
  );
  const period = { start: days?.arrival.toString() ?? '', end: days?.departure.toString() ?? '' };
  const check = useFreeRooms(days && !pending && may('availability.read') !== false ? hotelId : undefined, period);
  const free = room?.status !== 'Inactive' && check.data?.some((one) => one.roomId === row.roomId);
  const inactive = room?.status === 'Inactive';
  const failed = preview.notice === 'failed';
  const refused = preview.notice === 'refused';

  return {
    blocked,
    days,
    pending,
    setPending,
    check,
    inactive,
    failed,
    refused,
    disabled: !days || !!pending || !free || check.isFetching || check.isError || refused,
    free,
    change: (value: StayDays) => {
      preview.clear();
      choose(value);
    },
    hold: () => void preview.run(period),
  };
}
