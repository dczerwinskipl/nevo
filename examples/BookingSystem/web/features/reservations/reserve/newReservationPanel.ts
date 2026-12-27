import { useTranslation } from 'react-i18next';

import { definePanel } from '../../../shared/panel/definePanel';
import { ChooseRoom } from './ChooseRoom';
import { Summary } from './Summary';

/** The parameters of the address that are only of a new reservation. */
export const NEW_RESERVATION_SEARCH = ['arrival', 'departure', 'people', 'stayRoom', 'sameRoom'] as const;

export const newReservationPanel = definePanel({
  id: 'new-reservation',
  first: 'choose',
  steps: {
    choose: { useTitle: () => useTranslation().t('reservations.new'), content: ChooseRoom },
    summary: { useTitle: () => useTranslation().t('reservations.summary'), content: Summary },
  },
});
