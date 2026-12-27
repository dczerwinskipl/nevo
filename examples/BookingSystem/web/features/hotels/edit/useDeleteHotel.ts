import { useNavigate, useRouter } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { deleteHotel } from '../api';
import type { HotelChange } from './useHotelChange';

/**
 * "Delete hotel", after its question. With a right for all hotels the hotel leaves the list and its panel closes,
 * otherwise it loses its name and stays.
 */
export function useDeleteHotel(hotel: ManagedHotel, change: HotelChange, clearName: () => void) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const router = useRouter();
  const notify = useNotify();
  const label = useHotelLabel();
  const { managesAll } = useHotel();
  const [refusedForRooms, setRefusedForRooms] = useState(false);
  const { hotelId } = hotel;

  async function remove() {
    const former = label(hotelId, hotel.name);
    let answer = await change.send('delete', () => deleteHotel(hotelId));
    // Deleted meanwhile is what was wanted.
    if (answer === 'gone') {
      answer = 'done';
    }
    if (answer === undefined) {
      return;
    }
    if (answer !== 'done') {
      if (answer === 'has-rooms') {
        setRefusedForRooms(true);
        change.readRooms(hotelId);
      }
      if (answer === 'has-rooms' || answer === 'changed') {
        void change.readAgain();
      }
      change.answered({ action: 'delete', kind: answer });
      return;
    }
    // The panel closes before the hotel leaves the list, unless the user has gone somewhere else meanwhile.
    if (managesAll && router.latestLocation.pathname === `/hotels/${hotelId}`) {
      await navigate({ to: '/hotels', search: true, resetScroll: false });
    }
    change.show((hotels) => hotels.filter((one) => one.hotelId !== hotelId));
    clearName();
    change.answered();
    notify(t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', { name: former }));
    await change.read('delete');
  }

  return { remove, refusedForRooms };
}
