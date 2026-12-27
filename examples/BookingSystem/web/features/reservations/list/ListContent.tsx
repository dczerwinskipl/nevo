import { Alert, Button, EmptyState, InlineNote, Skeleton, Typography } from '@nevo/ui';
import { TriangleAlert } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useSlow } from '../../../shared/useSlow';
import { isForbidden } from '../../../shared/api/refusal';
import type { ReservationView, useReservations } from '../read-model';
import { NothingToShow } from './NothingToShow';
import { ReservationTable } from './ReservationTable';
import { useFocusRowAfterReading } from './useFocusRowAfterReading';

interface ListContentProps {
  list: ReturnType<typeof useReservations>;
  view: ReservationView;
  filtered: boolean;
  noRoomInUse: boolean;
  selectedId?: string;
  onOpen: (reservationId: string) => void;
  onAdd: () => void;
  onClear: () => void;
}

/** A view under its filters: its rows, why it has none, or why they are not there yet. */
export function ListContent({ list, view, filtered, noRoomInUse, selectedId, onOpen, onAdd, onClear }: ListContentProps) {
  const { t } = useTranslation();
  const slow = useSlow(!list.rows && !list.error);
  const focusRow = useFocusRowAfterReading(list.rows, list.reading);
  const retry = (index: number, button: HTMLElement) => {
    focusRow(index, button);
    list.retry();
  };

  if (!list.rows) {
    return list.error ? (
      <EmptyState
        actions={
          <Button onClick={(event) => retry(0, event.currentTarget)} variant="secondary">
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
    );
  }
  const outdated = list.outdated ? (
    <Alert
      actions={
        <Button onClick={(event) => retry(0, event.currentTarget)} size="sm" variant="secondary">
          {t('retry')}
        </Button>
      }
      role="alert"
      title={t('reservations.failed')}
      tone="danger"
    />
  ) : null;

  if (list.rows.length === 0) {
    return (
      <>
        {outdated}
        <NothingToShow
          filtered={filtered}
          noRoomInUse={noRoomInUse}
          onAdd={onAdd}
          onClear={onClear}
          view={view}
        />
      </>
    );
  }
  const shown = list.rows.length;

  return (
    <>
      {outdated}
      <ReservationTable onOpen={onOpen} rows={list.rows} selectedId={selectedId} view={view} />
      {list.moreFailed ? <Alert role="alert" title={t('reservations.failed')} tone="danger" /> : null}
      {list.hasMore ? (
        <div className="flex flex-wrap items-center justify-center gap-3">
          <Button
            disabled={list.readingMore}
            onClick={(event) => {
              focusRow(shown, event.currentTarget);
              list.more();
            }}
            variant="secondary"
          >
            {t('reservations.showMore')}
          </Button>
          <Typography as="p" className="m-0 text-content-secondary tabular-nums" variant="body-sm">
            {t('reservations.showing', { shown: list.rows.length, total: list.total })}
          </Typography>
        </div>
      ) : null}
    </>
  );
}
