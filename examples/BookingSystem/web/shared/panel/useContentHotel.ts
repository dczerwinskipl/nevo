import { useRouter } from '@tanstack/react-router';
import { useContext, useEffect } from 'react';

import { useHotel } from '../hotel';
import { isAddressOf, PanelContext } from './panel';

/**
 * For a panel whose content belongs to a hotel, which its address does not say: the application changes to that hotel,
 * as if it had been chosen in the navigation, and leaves the panel open. Show nothing of the content until it is
 * `shown`: it would stand under the name of another hotel. `not-here`: the hotel cannot be chosen.
 */
export function useContentHotel(contentHotelId: string | undefined): 'unknown' | 'shown' | 'not-here' {
  const panel = useContext(PanelContext);
  const router = useRouter();
  const { hotelId, hotels, showHotel } = useHotel();
  const choosable = hotels.some((hotel) => hotel.hotelId === contentHotelId);

  useEffect(() => {
    // An answer for a panel that is no longer open never changes the hotel.
    if (contentHotelId && choosable && panel && isAddressOf(panel, router.latestLocation.pathname)) {
      showHotel(contentHotelId);
    }
  }, [contentHotelId, choosable, hotelId]);

  if (!contentHotelId) {
    return 'unknown';
  }

  return !choosable ? 'not-here' : contentHotelId === hotelId ? 'shown' : 'unknown';
}
