import type { CalendarDate } from '@internationalized/date';
import { Field, InlineNote, NumberInput, Skeleton, Typography } from '@nevo/ui';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { StayCalendar } from '../calendar/StayCalendar';
import { useDayText } from './dayText';
import { RoomRows } from './RoomRows';
import { RoomsUnreadable } from './RoomsUnreadable';
import { nightsOf } from './stayDays';
import { useOfferedRooms } from './useOfferedRooms';
import { useStay } from './useStay';

export function ChooseRoom() {
  const { t, i18n } = useTranslation();
  const { hotelId } = useHotel();
  const { stay, first, today, change, chooseRoom } = useStay();
  const [pending, setPending] = useState<CalendarDate | null>(null);
  const dayText = useDayText(today);
  const rooms = useOfferedRooms(hotelId, stay);
  const { offered } = rooms;

  const section = (title: string, count?: number) => (
    <Typography as="h3" className="m-0 text-content-primary" variant="title-md">
      {title}
      {count === undefined ? null : (
        <Typography as="span" className="ml-2 text-content-secondary tabular-nums" variant="body-sm">
          {count}
        </Typography>
      )}
    </Typography>
  );
  const line = (text: string) => (
    <Typography as="p" className="m-0 text-content-secondary" variant="body-md">
      {text}
    </Typography>
  );

  return (
    <PanelBody>
      <div className="grid gap-4">
        {/* The calendar under this row must not move when a day is pressed: it would be released on another day. */}
        <div className="grid min-h-16 grid-cols-[minmax(0,1fr)_auto] items-start gap-3">
          <div aria-live="polite">
            <Typography as="p" className="m-0 text-content-primary" variant="title-md">
              {pending ? dayText.short(pending) : `${dayText.short(stay.arrival)} – ${dayText.short(stay.departure)}`}
            </Typography>
            <Typography as="p" className="m-0 text-content-secondary" variant="body-sm">
              {pending ? t('reservations.chooseDeparture') : t('reservations.nights', { count: nightsOf(stay) })}
            </Typography>
          </div>
          {/* One column that may shrink: the input of Nevo UI would otherwise keep its own width. */}
          <Field className="w-32 grid-cols-[minmax(0,1fr)]">
            <Field.Label>{t('reservations.people')}</Field.Label>
            <NumberInput
              maxValue={99}
              minValue={1}
              onChange={(people) => Number.isFinite(people) && change({ people })}
              showSteppers
              value={stay.people}
            />
          </Field>
        </div>

        <StayCalendar
          firstDay={first}
          labels={{
            calendar: t('reservations.calendar'),
            earlier: t('reservations.earlierWeeks'),
            later: t('reservations.laterWeeks'),
            today: t('days.today'),
          }}
          locale={i18n.language === 'pl' ? 'pl-PL' : 'en-GB'}
          onChange={change}
          onPending={setPending}
          today={today}
          value={stay}
        />

        {/* Not shown while a departure is being chosen, but still as high: nothing above it may scroll away. */}
        <div className={pending ? 'invisible grid gap-4' : 'grid gap-4'}>
          {rooms.failed ? (
            <RoomsUnreadable onRetry={rooms.retry} />
          ) : rooms.loading ? (
            <div className="grid gap-2">
              {section(t('reservations.freeRooms'))}
              <Skeleton className="h-11" />
              <Skeleton className="h-11" />
              <Skeleton className="h-11" />
              {rooms.slow ? (
                <div role="status">
                  <InlineNote>{t('panel.slow')}</InlineNote>
                </div>
              ) : null}
            </div>
          ) : !offered?.total ? (
            line(t(rooms.noRoom ? 'reservations.noRooms' : 'reservations.noFreeRooms'))
          ) : (
            <>
              <div className="grid gap-2">
                {section(t('reservations.freeRooms'), offered.total)}
                {offered.fitting.length ? (
                  <RoomRows onChoose={chooseRoom} rooms={offered.fitting} />
                ) : (
                  line(t('reservations.noneLarge', { count: stay.people }))
                )}
              </div>
              {offered.tooSmall.length ? (
                <div className="grid gap-2">
                  {section(t('reservations.tooSmall', { count: stay.people }))}
                  <RoomRows onChoose={chooseRoom} rooms={offered.tooSmall} />
                </div>
              ) : null}
            </>
          )}
        </div>
      </div>
    </PanelBody>
  );
}
