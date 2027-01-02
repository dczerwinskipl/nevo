import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { sayChangedSince } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStep } from '../../../shared/step/useStep';
import { deleteHotelOperation } from './operations';
import type { HotelChange } from './useHotelChange';

/**
 * "Delete hotel", after its question. With a right for all hotels the hotel leaves the list and its panel closes,
 * otherwise it loses its name and stays.
 */
export function useDeleteHotel(hotel: ManagedHotel, change: HotelChange, onDeleted: () => void) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const operation = useOperation(deleteHotelOperation);
  const step = useStep();
  const label = useHotelLabel();
  const { managesAll } = useHotel();
  const [refusedForRooms, setRefusedForRooms] = useState(false);
  const { hotelId } = hotel;

  async function remove() {
    const former = label(hotelId, hotel.name);
    let answer = await change.send('delete', former, () => operation.run({ version: hotel.version ?? '', hotelId }));
    // Deleted meanwhile is what was wanted.
    if (answer === 'gone') {
      answer = 'done';
    }
    if (answer === undefined) {
      return;
    }
    // The new question is about the hotel as it is now. Unread, it is only a deletion that failed.
    if (answer === 'changed') {
      if (!(await change.readAgain())) {
        answer = 'failed';
      } else if (change.hotelNamed(hotelId) === undefined) {
        // Somebody else deleted it, or took its name.
        answer = 'done';
      }
    }
    if (answer !== 'done') {
      if (answer === 'has-rooms') {
        setRefusedForRooms(true);
        change.readRooms(hotelId);
      }
      if (answer === 'has-rooms') {
        void change.readAgain();
      }
      change.answered({ action: 'delete', kind: answer });
      return;
    }
    // The panel closes before the hotel leaves the list, unless the user has gone somewhere else meanwhile.
    if (managesAll && !change.left()) {
      await navigate({ to: '/hotels', search: true, resetScroll: false });
    }
    change.show((hotels) => hotels.filter((one) => one.hotelId !== hotelId));
    onDeleted();
    change.answered();
    // A repetition is told only once the list was read: a hotel that stays may have been named since (N4).
    const since = change.repeatedAs();
    const deleted = t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', { name: former });
    if (since === undefined) {
      notify(deleted);
    }
    const read = await change.read('delete');
    const present = read && !change.left() ? change.hotelVersion(hotelId) : undefined;
    if (since !== undefined && !sayChangedSince(step, t('hotels.delete'), since, present)) {
      notify(deleted);
    }
  }

  return { remove, refusedForRooms };
}
