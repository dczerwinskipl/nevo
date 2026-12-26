import { useNavigate } from '@tanstack/react-router';
import { Plus } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { Page } from '../../../shared/page/Page';
import { mayReserve } from '../../../shared/rights';

export function ReservationsPage() {
  const { t } = useTranslation();

  const navigate = useNavigate();
  const { may } = useHotel();
  const add = () => void navigate({ to: '/reservations/new' });

  return (
    <Page
      actions={
        mayReserve(may)
          ? [{ id: 'add', icon: Plus, label: t('reservations.add'), primary: true, onPress: add }]
          : undefined
      }
      title={t('reservations.title')}
    />
  );
}
