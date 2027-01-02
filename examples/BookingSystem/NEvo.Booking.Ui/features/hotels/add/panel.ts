import { useTranslation } from 'react-i18next';

import { definePanel } from '../../../shared/panel/definePanel';
import { NewHotelPanel } from './NewHotelPanel';

export const newHotelPanel = definePanel({
  id: 'new-hotel',
  first: 'hotel',
  hotelLine: false,
  steps: { hotel: { useTitle: () => useTranslation().t('hotels.new'), content: NewHotelPanel } },
});
