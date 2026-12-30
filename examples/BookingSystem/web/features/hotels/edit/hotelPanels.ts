import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel } from '../../../shared/hotel';
import { definePanel } from '../../../shared/panel/definePanel';
import type { PanelParams } from '../../../shared/panel/panel';
import { HotelPanel } from './HotelPanel';
import { NewHotelPanel } from './NewHotelPanel';

function useHotelTitle({ id }: PanelParams) {
  const { managed } = useHotel();
  const label = useHotelLabel();

  return label(id!, managed.find((hotel) => hotel.hotelId === id)?.name);
}

// The panel of a hotel is about that hotel, not the chosen one: no line with its name.
export const hotelPanel = definePanel({
  id: 'hotel',
  first: 'hotel',
  hotelLine: false,
  steps: { hotel: { useTitle: useHotelTitle, content: HotelPanel } },
});

export const newHotelPanel = definePanel({
  id: 'new-hotel',
  first: 'hotel',
  hotelLine: false,
  steps: { hotel: { useTitle: () => useTranslation().t('hotels.new'), content: NewHotelPanel } },
});
