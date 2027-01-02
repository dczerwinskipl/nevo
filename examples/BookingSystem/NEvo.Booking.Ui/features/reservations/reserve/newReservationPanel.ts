import { useTranslation } from 'react-i18next';

import { definePanel } from '../../../shared/panel/definePanel';
import { ChooseRoom } from './ChooseRoom';
import { Summary } from './Summary';

export { NEW_RESERVATION_SEARCH } from './useStay';

export const newReservationPanel = definePanel({
  id: 'new-reservation',
  first: 'choose',
  steps: {
    choose: { useTitle: () => useTranslation().t('reservations.new'), content: ChooseRoom },
    summary: { useTitle: () => useTranslation().t('reservations.summary'), content: Summary },
  },
});
