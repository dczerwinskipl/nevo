import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { Page } from '../../../shared/page/Page';

export function ReservationPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();

  return (
    <Page
      back={{ label: t('reservations.back'), onBack: () => void navigate({ to: '/reservations' }) }}
      title={t('reservations.one')}
    />
  );
}
