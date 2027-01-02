import type { CalendarDate } from '@internationalized/date';
import { Alert, Field, InlineNote, NumberInput, Typography } from '@nevo/ui';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useStepStore } from '../../../shared/step/useStep';
import { StayCalendar } from '../calendar/StayCalendar';
import { useDayText } from '../dayText';
import { FreeRooms } from './FreeRooms';
import { MOST_PEOPLE, nightsOf } from './stayDays';
import type { ChooseRefusal } from './useReserveRoom';
import { useStay } from './useStay';

const CHOOSE_STEP = 'new-reservation/choose';

export function ChooseRoom() {
  const { t, i18n } = useTranslation();
  const { stay, first, today, change, chooseRoom } = useStay();
  const [pending, setPending] = useState<CalendarDate | null>(null);
  const dayText = useDayText(today);
  const store = useStepStore();
  const handoff = store.outcome(CHOOSE_STEP) as ChooseRefusal | undefined;
  const refusal = handoff?.refusal;
  const room = handoff?.room;

  return (
    <PanelBody
      bar={
        refusal === 'taken' ? (
          <ActionBar
            actions={[]}
            message={{
              action: 'reserve',
              content: (
                <Alert className="break-words" role="alert" title={t('reservations.taken', { room })} tone="attention">
                  {t('reservations.updated')}
                </Alert>
              ),
            }}
          />
        ) : null
      }
    >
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
              decrementAriaLabel={t('reservations.fewerPeople')}
              incrementAriaLabel={t('reservations.morePeople')}
              maxValue={MOST_PEOPLE}
              minValue={1}
              onChange={(people) => Number.isFinite(people) && change({ people })}
              showSteppers
              value={stay.people}
            />
          </Field>
        </div>

        {/* The calendar shows other days than the address names, so it has to be said. */}
        {stay.unusable || refusal === 'arrival' ? (
          <div role="alert">
            <InlineNote tone="danger">{t('reservations.earliestArrival', { day: dayText.short(first) })}</InlineNote>
          </div>
        ) : null}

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
          <FreeRooms onChoose={chooseRoom} stay={stay} />
        </div>
      </div>
    </PanelBody>
  );
}
