import { useTranslation } from 'react-i18next';

import { Page } from '../../../shared/page/Page';

export function ReservationsPage() {
  const { t } = useTranslation();

  return <Page title={t('reservations.title')} />;
}
