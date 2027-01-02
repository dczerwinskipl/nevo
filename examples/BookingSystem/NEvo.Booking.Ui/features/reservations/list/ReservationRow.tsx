import { parseDate, type CalendarDate } from '@internationalized/date';
import { cn, Icon, InformationList, Typography } from '@nevo/ui';
import { ChevronRight } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { usePhoneWindow } from '../../../shared/page/usePhoneWindow';
import { useDayText } from '../dayText';
import { confirmByOf, stateOf, useClock, type Reservation, type ReservationView } from '../read-model';
import { COLUMNS, LINES, NARROW, WIDE } from './columns';
import { StateLine, WaitingTime } from './StateText';

/** New days count in "Waiting": they are what waits. */
const daysOf = (reservation: Reservation, view: ReservationView) =>
  view === 'Waiting' && reservation.proposal ? reservation.proposal : reservation;

export interface ReservationRowProps {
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

export function ReservationRow({ reservation, view, today, sameDay, joined, selected, onOpen }: ReservationRowProps) {
  const { t } = useTranslation();
  const phone = usePhoneWindow();
  const dayText = useDayText(today);
  const now = useClock(confirmByOf(reservation));
  const state = stateOf(reservation, now);
  const days = daysOf(reservation, view);
  const start = parseDate(days.start);
  const end = parseDate(days.end);
  const nights = end.compare(start);
  const withYear = view === 'Past' || start.year > today.year + 1;
  const waiting = view === 'Waiting';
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
            phone && 'min-h-11',
            LINES,
            COLUMNS[waiting ? 'waiting' : 'days'],
          )}
          onClick={onOpen}
          type="button"
        >
          {/* The first place of a line: the time in "Waiting", the day of arrival elsewhere. */}
          {waiting ? (
            <Typography as="span" className="tabular-nums" variant="body-md">
              <WaitingTime now={now} state={state} />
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
              <StateLine state={state} waiting={waiting} />
            </Typography>
          </span>
          {waiting ? null : (
            <Typography as="span" className={WIDE} variant="body-sm">
              <StateLine state={state} waiting={waiting} />
            </Typography>
          )}
        </button>
      </InformationList.Content>
      {phone ? (
        <InformationList.Trailing className="pointer-events-none self-center">
          <Icon className="text-content-muted" decorative name={ChevronRight} />
        </InformationList.Trailing>
      ) : null}
    </InformationList.Item>
  );
}
