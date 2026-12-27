import { createElement } from 'react';
import { useTranslation } from 'react-i18next';

import { definePanel } from '../../../shared/panel/definePanel';
import { ReservationDetails } from './ReservationDetails';

function Dates(props: Parameters<typeof ReservationDetails>[0]) {
  return createElement(ReservationDetails, { ...props, dates: true });
}

export const reservationPanel = definePanel({
  id: 'reservation',
  first: 'details',
  steps: {
    details: { useTitle: () => useTranslation().t('reservations.one'), content: ReservationDetails },
    dates: { useTitle: () => useTranslation().t('reservations.changeDates'), content: Dates },
  },
});
