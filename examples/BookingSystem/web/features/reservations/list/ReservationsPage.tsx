import { useNavigate, useRouterState } from '@tanstack/react-router';
import { Plus } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ListWithPanel } from '../../../shared/panel/ListWithPanel';
import { mayReserve } from '../../../shared/rights';
import { reservationPanelAt } from './reservationPanels';

export function ReservationsPage() {
  const { t } = useTranslation();

  const navigate = useNavigate();
  const pathname = useRouterState({ select: (router) => router.location.pathname });
  const { may } = useHotel();
  const add = () => void navigate({ to: '/reservations/new', search: true, resetScroll: false });

  return (
    <ListWithPanel
      actions={
        mayReserve(may)
          ? [{ id: 'add', icon: Plus, label: t('reservations.add'), primary: true, onPress: add }]
          : undefined
      }
      panel={reservationPanelAt(pathname)}
      title={t('reservations.title')}
    />
  );
}
