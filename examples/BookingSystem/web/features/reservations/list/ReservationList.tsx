import { InlineNote } from '@nevo/ui';
import { useRef } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ViewTabs } from '../../../shared/page/ViewTabs';
import {
  confirmByOf,
  useReadAgainWhenTimeRunsOut,
  useReservations,
  useWaiting,
  type ReservationView,
} from '../read-model';
import { ListFilters } from './ListFilters';
import { ListContent } from './ListContent';
import { useListAddress } from './useListAddress';
import { useRoomFilter } from './useRoomFilter';
import { WaitingLabel } from './WaitingLabel';

/** The three views of the reservations of the chosen hotel, with their filters. */
export function ReservationList({
  selectedId,
  panelOpen,
  onOpen,
  onAdd,
}: {
  selectedId?: string;
  panelOpen: boolean;
  onOpen: (reservationId: string) => void;
  onAdd: () => void;
}) {
  const { t } = useTranslation();
  const { hotelId, may } = useHotel();
  const { address, change } = useListAddress();
  const { view, days } = address;
  // Without the right to the rooms of the hotel nothing is asked about them; unknown rights do not rule it out.
  const mayReadRooms = may('rooms.read') !== false;
  const rooms = useRoomFilter(mayReadRooms ? hotelId : undefined, address.roomId, mayReadRooms);
  const list = useReservations(
    hotelId,
    view,
    { roomId: rooms.roomId, start: days?.first.toString(), end: days?.last.toString() },
    rooms.known,
  );
  const waiting = useWaiting(hotelId);
  useReadAgainWhenTimeRunsOut(hotelId, [waiting.confirmBy, ...(list.rows ?? []).map(confirmByOf)]);
  const filtered = rooms.roomId !== undefined || days !== undefined;
  // The control that stays when the ones that clear the filters are gone.
  const afterClear = useRef<HTMLButtonElement>(null);
  const clear = () => {
    change({ roomId: undefined, days: undefined });
    afterClear.current?.focus();
  };
  const namesMissing = list.rows?.some((row) => row.roomName === null);
  // When the rooms cannot be read, the chosen one is still named: by the rows, when they know it.
  const options =
    rooms.unreadable && rooms.roomId
      ? [
          {
            roomId: rooms.roomId,
            name: list.rows?.find((row) => row.roomId === rooms.roomId)?.roomName ?? t('reservations.noName'),
            status: 'Active' as const,
          },
        ]
      : rooms.rooms;

  return (
    <ViewTabs<ReservationView>
      label={t('reservations.which')}
      floating={!panelOpen}
      onChange={(next) => change({ view: next })}
      value={view}
      views={[
        { id: 'Current', name: t('reservations.views.current'), label: t('reservations.views.current') },
        {
          id: 'Waiting',
          name: t('reservations.views.waiting'),
          label: <WaitingLabel confirmBy={waiting.confirmBy} total={waiting.total} />,
        },
        {
          id: 'Past',
          name: t('reservations.views.past'),
          label: t('reservations.views.past'),
          shortLabel: t('reservations.views.pastShort'),
        },
      ]}
    >
      <div className="@container/list grid grid-cols-[minmax(0,1fr)] gap-3">
        <ListFilters
          afterClear={afterClear}
          days={days}
          onChange={change}
          onClear={clear}
          roomId={rooms.roomId}
          roomOffered={mayReadRooms}
          rooms={options}
          roomsUnreadable={rooms.unreadable}
          total={list.total}
        />
        {namesMissing ? <InlineNote tone="attention">{t('reservations.namesMissing')}</InlineNote> : null}
        <ListContent
          filtered={filtered}
          list={list}
          noRoomInUse={rooms.noRoomInUse}
          onAdd={onAdd}
          onClear={clear}
          onOpen={onOpen}
          selectedId={selectedId}
          view={view}
        />
      </div>
    </ViewTabs>
  );
}
