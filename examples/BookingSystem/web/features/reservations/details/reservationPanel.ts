import { useTranslation } from 'react-i18next';

import { definePanel } from '../../../shared/panel/definePanel';
import { ChangeDates } from '../change-dates/ChangeDates';
import { ReservationDetails } from './ReservationDetails';

export const reservationPanel = definePanel({
  id: 'reservation',
  first: 'details',
  steps: {
    details: { useTitle: () => useTranslation().t('reservations.one'), content: ReservationDetails },
    dates: { useTitle: () => useTranslation().t('reservations.changeDates'), content: ChangeDates },
  },
});
