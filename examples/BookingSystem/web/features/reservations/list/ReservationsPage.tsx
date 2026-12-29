import { useNavigate, useRouterState } from '@tanstack/react-router';
import { Plus } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ListWithPanel } from '../../../shared/panel/ListWithPanel';
import { searchWithout } from '../../../shared/panel/panel';
import { mayReserve } from '../../../shared/rights';
import { roomsInUse, useRooms } from '../../rooms/read-model';
import { ArrivalHandoff, useArrivalHandoffState } from '../arrivalHandoff';
import { NEW_RESERVATION_SEARCH } from '../reserve/newReservationPanel';
import { ReserveRoom, useReservationRequest } from '../reserve/useReserveRoom';
import { ListToCome } from './ListToCome';
import { ReservationList } from './ReservationList';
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
  const open = (reservationId: string) =>
    void navigate({
      to: '/reservations/$reservationId',
      params: { reservationId },
      // The days of a reservation that was being made are not taken along.
      search: ((search: object) => searchWithout(search, NEW_RESERVATION_SEARCH)) as never,
      resetScroll: false,
    });
  const panel = reservationPanelAt(pathname);
  // Only the address of one reservation gets here without the right: the list waits for the hotel of the reservation.
  // An unknown right is not a missing one.
  const listRuledOut = may('reservations.read') === false;
  const request = useReservationRequest();
  const arrival = useArrivalHandoffState();

  return (
    <ArrivalHandoff value={arrival}>
      <ReserveRoom value={request}>
        <ListWithPanel
          actions={
            mayReserve(may)
              ? [{ id: 'add', icon: Plus, label: t('reservations.add'), primary: true, disabled: noRoom, onPress: add }]
              : undefined
          }
          panel={panel}
          title={t('reservations.title')}
        >
          {listRuledOut ? (
            panel?.params.id ? <ListToCome reservationId={panel.params.id} /> : null
          ) : (
            <ReservationList
              key={hotelId}
              onAdd={add}
              onOpen={open}
              panelOpen={panel !== null}
              selectedId={panel?.params.id}
            />
          )}
        </ListWithPanel>
      </ReserveRoom>
    </ArrivalHandoff>
  );
}
