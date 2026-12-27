import { getLocalTimeZone, parseDate, today as todayIn, type CalendarDate } from '@internationalized/date';
import { cn, Icon, InformationList, Typography, useWorkspaceCapabilities } from '@nevo/ui';
import { ChevronRight } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useDayText } from '../dayText';
import { confirmByOf, stateOf, useClock, type Reservation, type ReservationView } from '../read-model';
import { rowWords } from './rowState';
import { WithTime } from './WithTime';

/** From this width of the list the row has columns, below it lines. */
const COLUMNS: Record<'days' | 'waiting', string> = {
  days: '@[38rem]:grid-cols-[8.5rem_7.5rem_4rem_minmax(0,1fr)_minmax(0,2fr)]',
  waiting: '@[38rem]:grid-cols-[8rem_7rem_7rem_4rem_minmax(0,1fr)]',
};
const LINES = 'grid grid-cols-[7.5rem_minmax(0,1fr)] gap-x-2 @[38rem]:gap-x-3';
const WIDE = 'hidden @[38rem]:block';
const NARROW = '@[38rem]:hidden';

/** New days count in "Waiting": they are what waits. */
const daysOf = (reservation: Reservation, view: ReservationView) =>
  view === 'Waiting' && reservation.proposal ? reservation.proposal : reservation;

interface RowProps {
  reservation: Reservation;
  view: ReservationView;
  today: CalendarDate;
  /** The row above has the same day of arrival, which is then not written again. */
  sameDay: boolean;
  /** The next row has the same day: no line between the two. */
  joined: boolean;
  selected: boolean;
  onOpen: () => void;
}

function Row({ reservation, view, today, sameDay, joined, selected, onOpen }: RowProps) {
  const { t, i18n } = useTranslation();
  const { supportsSplit } = useWorkspaceCapabilities();
  const dayText = useDayText(today);
  const now = useClock(confirmByOf(reservation));
  const state = stateOf(reservation, now);
  const days = daysOf(reservation, view);
  const start = parseDate(days.start);
  const end = parseDate(days.end);
  const nights = end.compare(start);
  const withYear = view === 'Past' || start.year > today.year + 1;
  const waiting = view === 'Waiting';
  const words = rowWords(state);
  // In "Waiting" the time has a column of its own, and only new dates are said beside the room.
  const stateLine = waiting ? (
    state.kind === 'newDates' ? (
      <span className="block text-content-secondary">{t('reservations.state.newDates')}</span>
    ) : null
  ) : (
    <span className={state.kind === 'confirmed' ? 'sr-only' : 'block text-content-secondary'}>
      <WithTime textKey={words.key} time={words.time} />
    </span>
  );
  const time =
    waiting && state.kind !== 'confirmed' && state.kind !== 'cancelled' ? (
      state.left ? (
        <WithTime textKey="reservations.left" time={words.time} />
      ) : (
        <span className="text-content-secondary">
          {t('reservations.ranOutAt', {
            time: new Intl.DateTimeFormat(i18n.language === 'pl' ? 'pl' : 'en-GB', { timeStyle: 'short' }).format(
              state.confirmBy,
            ),
          })}
        </span>
      )
    ) : null;
  const arrival = (
    <span className="min-w-0">
      <span className="sr-only">{t('reservations.arrival')} </span>
      {/* Every row says its day to a screen reader; on the screen a day is written once. */}
      <Typography as="span" className={cn(sameDay && 'sr-only')} variant={view === 'Waiting' ? 'body-md' : 'title-sm'}>
        {dayText.short(start, withYear)}
      </Typography>
    </span>
  );
  const room = (
    <Typography
      as="span"
      className={cn('min-w-0 break-words', reservation.roomName === null && 'text-content-secondary')}
      variant="title-sm"
    >
      {reservation.roomName ?? t('reservations.noName')}
    </Typography>
  );

  return (
    <InformationList.Item
      className={cn(joined && 'border-b-0')}
      data-focus-key={reservation.reservationId}
      interactive
      selected={selected}
    >
      <InformationList.Content>
        <button
          aria-current={selected || undefined}
          className={cn(
            'pointer-events-auto w-full cursor-pointer items-baseline text-left text-content-primary after:absolute after:inset-0',
            !supportsSplit && 'min-h-11',
            LINES,
            COLUMNS[waiting ? 'waiting' : 'days'],
          )}
          onClick={onOpen}
          type="button"
        >
          {/* The first place of a line: the time in "Waiting", the day of arrival elsewhere. */}
          {waiting ? (
            <Typography as="span" className="tabular-nums" variant="body-md">
              {time}
            </Typography>
          ) : (
            <span className="flex">{arrival}</span>
          )}
          {waiting ? <span className={WIDE}>{arrival}</span> : null}
          <Typography as="span" className={cn(WIDE, 'tabular-nums')} variant="body-md">
            <span className="sr-only">{t('reservations.departure')} </span>
            {dayText.short(end)}
          </Typography>
          <Typography as="span" className={cn(WIDE, 'text-content-secondary tabular-nums')} variant="body-md">
            <span aria-hidden>{nights}</span>
            <span className="sr-only">{t('reservations.nights', { count: nights })}</span>
          </Typography>
          <span className="min-w-0">
            <span className="flex break-words">{room}</span>
            <Typography as="span" className={cn(NARROW, 'block text-content-secondary')} variant="body-sm">
              {waiting
                ? `${dayText.range(start, end)}, ${t('reservations.nights', { count: nights })}`
                : t('reservations.until', {
                    day: dayText.date(end),
                    nights: t('reservations.nights', { count: nights }),
                  })}
            </Typography>
            <Typography as="span" className={cn(waiting ? '' : NARROW, 'block')} variant="body-sm">
              {stateLine}
            </Typography>
          </span>
          {waiting ? null : (
            <Typography as="span" className={WIDE} variant="body-sm">
              {stateLine}
            </Typography>
          )}
        </button>
      </InformationList.Content>
      {supportsSplit ? null : (
        <InformationList.Trailing className="pointer-events-none self-center">
          <Icon className="text-content-muted" decorative name={ChevronRight} />
        </InformationList.Trailing>
      )}
    </InformationList.Item>
  );
}

/** The names of the columns, when there are columns. Every row says them to a screen reader itself. */
function Headings({ view }: { view: ReservationView }) {
  const { t } = useTranslation();
  const waiting = view === 'Waiting';
  const names = [...(waiting ? ['time'] : []), 'arrival', 'departure', 'nightsLabel', 'room'];

  return (
    <div aria-hidden className="hidden rounded-control bg-surface-hover px-2 py-1.5 @[38rem]:block">
      <div className={cn('grid gap-x-3', COLUMNS[waiting ? 'waiting' : 'days'])}>
        {names.map((name) => (
          <Typography as="span" className="text-content-secondary" key={name} variant="label-sm">
            {t(`reservations.${name}` as never)}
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
          <Row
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
