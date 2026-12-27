import { useNavigate, useRouterState } from '@tanstack/react-router';
import { Plus } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ListWithPanel } from '../../../shared/panel/ListWithPanel';
import { mayReserve } from '../../../shared/rights';
import { roomsInUse, useRooms } from '../../rooms/read-model';
import { reservationPanelAt } from './reservationPanels';

export function ReservationsPage() {
  const { t } = useTranslation();

  const navigate = useNavigate();
  const pathname = useRouterState({ select: (router) => router.location.pathname });
  const { hotelId, may } = useHotel();
  // Not before the rooms are read: a hotel whose rooms cannot be read is not one without rooms.
  const rooms = useRooms(mayReserve(may) ? hotelId : undefined);
  const noRoom = rooms.data !== undefined && roomsInUse(rooms.data).length === 0;
  const add = () => void navigate({ to: '/reservations/new', search: true, resetScroll: false });

  return (
    <ListWithPanel
      actions={
        mayReserve(may)
          ? [{ id: 'add', icon: Plus, label: t('reservations.add'), primary: true, disabled: noRoom, onPress: add }]
          : undefined
      }
      panel={reservationPanelAt(pathname)}
      title={t('reservations.title')}
    />
  );
}
