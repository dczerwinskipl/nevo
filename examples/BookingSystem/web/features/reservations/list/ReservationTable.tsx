import { getLocalTimeZone, today as todayIn } from '@internationalized/date';
import { cn, InformationList, Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import type { Reservation, ReservationView } from '../read-model';
import { COLUMNS } from './columns';
import { ReservationRow } from './ReservationRow';

/** The names of the columns, when there are columns. Every row says them to a screen reader itself. */
function Headings({ view }: { view: ReservationView }) {
  const { t } = useTranslation();
  const waiting = view === 'Waiting';
  const names: readonly ('time' | 'arrival' | 'departure' | 'nightsLabel' | 'room')[] = [
    ...(waiting ? (['time'] as const) : []),
    'arrival',
    'departure',
    'nightsLabel',
    'room',
  ];

  return (
    <div aria-hidden className="hidden rounded-control bg-surface-hover px-2 py-1.5 @[38rem]:block">
      <div className={cn('grid gap-x-3', COLUMNS[waiting ? 'waiting' : 'days'])}>
        {names.map((name) => (
          <Typography as="span" className="text-content-secondary" key={name} variant="label-sm">
            {t(`reservations.${name}`)}
          </Typography>
        ))}
      </div>
    </div>
  );
}

export function ReservationTable({
  rows,
  view,
  selectedId,
  onOpen,
}: {
  rows: readonly Reservation[];
  view: ReservationView;
  selectedId?: string;
  onOpen: (reservationId: string) => void;
}) {
  const today = todayIn(getLocalTimeZone());

  return (
    <div>
      <Headings view={view} />
      <InformationList>
        {rows.map((row, index) => (
          <ReservationRow
            key={row.reservationId}
            onOpen={() => onOpen(row.reservationId)}
            reservation={row}
            joined={view !== 'Waiting' && rows[index + 1]?.start === row.start}
            sameDay={view !== 'Waiting' && rows[index - 1]?.start === row.start}
            selected={row.reservationId === selectedId}
            today={today}
            view={view}
          />
        ))}
      </InformationList>
    </div>
  );
}
