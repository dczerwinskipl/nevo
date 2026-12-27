import { Alert, Button, EmptyState, InlineNote, Skeleton, Typography } from '@nevo/ui';
import { TriangleAlert } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ViewTabs } from '../../../shared/page/ViewTabs';
import { useSlow } from '../../../shared/useSlow';
import {
  confirmByOf,
  isForbidden,
  useReadAgainWhenTimeRunsOut,
  useReservations,
  useWaiting,
  type ReservationView,
} from '../read-model';
import { ListFilters } from './ListFilters';
import { NothingToShow } from './NothingToShow';
import { ReservationTable } from './ReservationTable';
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
  const { hotelId } = useHotel();
  const { address, change } = useListAddress();
  const { view, days } = address;
  const rooms = useRoomFilter(hotelId, address.roomId);
  const list = useReservations(
    hotelId,
    view,
    { roomId: rooms.roomId, start: days?.first.toString(), end: days?.last.toString() },
    rooms.known,
  );
  const waiting = useWaiting(hotelId);
  useReadAgainWhenTimeRunsOut(hotelId, [waiting.confirmBy, ...(list.rows ?? []).map(confirmByOf)]);
  const slow = useSlow(!list.rows && !list.error);
  const filtered = rooms.roomId !== undefined || days !== undefined;
  const clear = () => change({ roomId: undefined, days: undefined });
  const namesMissing = rooms.unreadable || list.rows?.some((row) => row.roomName === null);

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
          days={days}
          onChange={change}
          onClear={clear}
          roomId={rooms.roomId}
          rooms={rooms.rooms}
          roomsUnreadable={rooms.unreadable}
          total={list.total}
        />
        {namesMissing ? <InlineNote tone="attention">{t('reservations.namesMissing')}</InlineNote> : null}
        {!list.rows ? (
          list.error ? (
            <EmptyState
              actions={
                <Button onClick={list.retry} variant="secondary">
                  {t('retry')}
                </Button>
              }
              description={t(isForbidden(list.error) ? 'noLongerAllowed.hint' : 'reservations.checkConnection')}
              icon={TriangleAlert}
              title={t(isForbidden(list.error) ? 'noLongerAllowed.title' : 'reservations.failed')}
              variant="pane"
            />
          ) : (
            <div className="grid gap-2">
              {[0, 1, 2, 3, 4].map((row) => (
                <Skeleton className="h-11" key={row} />
              ))}
              {slow ? (
                <div role="status">
                  <InlineNote>{t('panel.slow')}</InlineNote>
                </div>
              ) : null}
            </div>
          )
        ) : list.rows.length === 0 ? (
          <NothingToShow
            filtered={filtered}
            noRoomInUse={rooms.noRoomInUse}
            onAdd={onAdd}
            onClear={clear}
            view={view}
          />
        ) : (
          <>
            <ReservationTable onOpen={onOpen} rows={list.rows} selectedId={selectedId} view={view} />
            {list.moreFailed ? <Alert role="alert" title={t('reservations.failed')} tone="danger" /> : null}
            {list.hasMore ? (
              <div className="flex flex-wrap items-center justify-center gap-3">
                <Button disabled={list.readingMore} onClick={list.more} variant="secondary">
                  {t('reservations.showMore')}
                </Button>
                <Typography as="p" className="m-0 text-content-secondary tabular-nums" variant="body-sm">
                  {t('reservations.showing', { shown: list.rows.length, total: list.total })}
                </Typography>
              </div>
            ) : null}
          </>
        )}
      </div>
    </ViewTabs>
  );
}
