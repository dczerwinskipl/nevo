import { getLocalTimeZone, parseDate, today, type CalendarDate } from '@internationalized/date';
import { Alert, Button, InlineNote, Typography } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useFailureHotel, useHotel } from '../../../shared/hotel';
import { localeOf } from '../../../shared/i18n';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { Translated } from '../../../shared/panel/failures';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RetryButton } from '../../../shared/panel/RetryButton';
import { mayReserve } from '../../../shared/rights';
import { RightsOrRecovery } from '../../../shared/step/RightsOrRecovery';
import { useRecovery } from '../../../shared/step/useRecovery';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { useStepDraft } from '../../../shared/step/useStepDraft';
import { firstArrival } from '../arrivalDays';
import type { StayDays } from '../calendar/choiceOf';
import { StayCalendar } from '../calendar/StayCalendar';
import { useDayText } from '../dayText';
import { confirmByOf, useClock, type Reservation } from '../read-model';
import { StaySubject } from '../StaySubject';
import { ClosedDates } from './ClosedDates';
import { DatesHeading } from './DatesHeading';
import { datesStepOf } from './datesStepOf';
import { DatesNotice } from './DatesNotice';
import { KeepFocus } from './KeepFocus';
import { keptDaysOf } from './keptDays';
import { holdDatesOperation } from './operations';
import { useBlockedNights } from './useBlockedNights';
import { useHoldNewDates } from './useHoldNewDates';
import { useRoomFreeInDays } from './useRoomFreeInDays';

export function ChangeDates({ reservation: row }: { reservation: Reservation }) {
  const stepName = useStep();
  const store = useStepStore();
  // On a phone Nevo UI can mount the exiting step again after the address already moved back; draw nothing for it.
  const [mountedWhileLeft] = useState(() => store.isLeft(stepName));
  const { t, i18n } = useTranslation();
  const { may, readRightsAgain } = useHotel();
  const failureHotel = useFailureHotel();
  const navigate = useNavigate();
  const local = today(getLocalTimeZone());
  const first = firstArrival(local, today('UTC'));
  const day = useDayText(local);
  const describe = (start: CalendarDate, end: CalendarDate) =>
    day.range(start, end) + ', ' + t('reservations.nights', { count: end.compare(start) });

  const [kept, keep] = useStepDraft(keptDaysOf);
  const days: StayDays | null = kept ? { arrival: kept.arrival, departure: kept.departure } : null;
  const [pending, setPending] = useState<CalendarDate | null>(null);
  const period = days ? { start: days.arrival.toString(), end: days.departure.toString() } : undefined;
  const rightsUnknown = may('reservations.read') === undefined || may('reservations.manage') === undefined;
  // Days chosen on a version that is no longer the present one are checked and confirmed anew (N6, N9).
  const held = useHoldNewDates(row, kept !== undefined && kept.version !== row.version);
  const { shown: present, changed, busy, expired, endingFor, isUnanswered, clear, hold: submit } = held;
  const choose = (value: StayDays | null) => {
    keep(
      value
        ? {
            arrival: value.arrival.toString(),
            departure: value.departure.toString(),
            version: present.version,
            hotelId: present.hotelId,
          }
        : undefined,
    );
  };
  const clock = useClock(confirmByOf(present));
  const now = expired ? Math.max(clock, confirmByOf(present) ?? 0) : clock;
  const step = datesStepOf(present, now, today('UTC').toString());
  const heading = useRef<HTMLDivElement>(null);
  const start = parseDate(present.start);
  const end = parseDate(present.end);
  const blocked = useBlockedNights(present);
  const { inactive, check, checkForbidden, free } = useRoomFreeInDays(present, days, pending);
  // Days chosen before a change may share a night with what is taken now.
  const fits =
    !days ||
    (days.arrival.compare(first) >= 0 &&
      ![...blocked].some((night) => night >= days.arrival.toString() && night < days.departure.toString()));

  const ending = endingFor(period);
  const retryingUnanswered = isUnanswered(period);
  const available = fits && (free || retryingUnanswered);
  const disabled =
    rightsUnknown ||
    step.kind !== 'open' ||
    !period ||
    !!pending ||
    !available ||
    (!retryingUnanswered && (check.isFetching || check.isError)) ||
    checkForbidden ||
    ending === 'refused' ||
    ending === 'late' ||
    ending === 'forbidden';

  // A hold has no notification of its own: done, the step goes back. Other days chosen meanwhile keep it open.
  const recovery = useRecovery([
    {
      operation: holdDatesOperation,
      action: t('dates.hold'),
      told: held.busy || endingFor(period) === 'failed',
      read: held.read,
      settled: (sent: { start: string; end: string }, outcome) => {
        const other = days && (days.arrival.toString() !== sent.start || days.departure.toString() !== sent.end);
        if (pending || other) {
          return;
        }
        choose(null);
        if (outcome === 'done') {
          held.done();
        }
      },
      failed: (answer, sent: { start: string; end: string }) => held.report(answer, sent),
      lost: () => ({
        title: <Translated id="dates.failed" />,
        subject: <StaySubject end={present.end} room={present.roomName} start={present.start} />,
        hotel: failureHotel(present.hotelId),
      }),
    },
  ]);

  const hold = {
    id: 'hold',
    label: t('dates.hold'),
    disabled,
    onPress: () => period && submit(period),
  };
  // Availability has the last word on the chosen days, also where nothing that was read takes them.
  const answered = !!check.data && !check.isFetching && !check.isError;
  const roomTaken = ending === 'refused' || (answered && !free && !retryingUnanswered);
  // For a room out of use no other days help, so nothing is said about them.
  const unusable = step.kind === 'open' && inactive;
  // A step that cannot send says why, whatever the last press answered.
  const notice = <DatesNotice chosen={!!days && !unusable} fits={fits && !roomTaken} step={step} />;
  const barMessage =
    ending === 'forbidden' ? (
      <Alert role="alert" tone="danger" title={t('noLongerAllowed.title')}>
        {t('noLongerAllowed.hint')}
      </Alert>
    ) : step.kind !== 'open' ? (
      notice
    ) : ending === 'failed' || ending === 'expired' ? (
      <Alert role="alert" tone="danger" title={t('dates.failed')}>
        {t('dates.unchanged')}
      </Alert>
    ) : ending === 'late' ? (
      <Alert role="alert" tone="danger" title={t('reservations.earliestArrival', { day: day.short(first) })} />
    ) : changed ? (
      notice
    ) : undefined;

  if (mountedWhileLeft) {
    return null;
  }

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[hold]}
          busy={busy ? 'hold' : recovery.running ? 'recovery' : undefined}
          message={barMessage ? { action: 'hold', content: barMessage } : undefined}
        />
      }
    >
      <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
        <RightsOrRecovery
          failedTitle={t('reservations.failed')}
          recovery={recovery}
          retryRights={readRightsAgain}
          rightsUnknown={rightsUnknown}
        />
        <DatesHeading
          days={step.kind === 'open' ? t('dates.now') + ' ' + describe(start, end) : undefined}
          marked={changed || step.kind !== 'open'}
          ref={heading}
          reservation={present}
          step={step}
        />
        {step.kind !== 'open' ? (
          <ClosedDates chosen={days} describe={describe} reservation={present} step={step} today={local} />
        ) : (
          <KeepFocus target={heading}>
            <StayCalendar
              value={days}
              blocked={blocked}
              today={local}
              present={{ arrival: start, departure: end }}
              firstDay={first}
              locale={localeOf(i18n.language)}
              labels={{
                calendar: t('reservations.calendar'),
                earlier: t('reservations.earlierWeeks'),
                later: t('reservations.laterWeeks'),
                today: t('days.today'),
                presentKey: t('dates.present'),
                newKey: t('dates.new'),
                takenKey: t('reservation.takenKey'),
              }}
              onPending={setPending}
              onChange={(value) => {
                clear();
                choose(value);
              }}
            />
            <div aria-live="polite">
              {inactive ? (
                <InlineNote>{t('reservation.outOfUseNoDates')}</InlineNote>
              ) : pending || !days ? (
                <InlineNote>{t(pending ? 'reservations.chooseDeparture' : 'dates.choose')}</InlineNote>
              ) : ending === 'refused' ? (
                <InlineNote tone="attention">
                  {t('dates.unavailable', { period: describe(days.arrival, days.departure) })}
                </InlineNote>
              ) : fits && !retryingUnanswered && check.isFetching ? (
                <InlineNote>{t('dates.checking')}</InlineNote>
              ) : checkForbidden ? (
                <Alert role="alert" tone="danger" title={t('noLongerAllowed.title')}>
                  {t('noLongerAllowed.hint')}
                </Alert>
              ) : !retryingUnanswered && check.isError ? (
                <Alert
                  tone="danger"
                  title={t('dates.unknown')}
                  actions={<RetryButton onRetry={() => void check.refetch()} />}
                >
                  {t('dates.notHeld', { dates: day.range(days.arrival, days.departure) })}
                </Alert>
              ) : (
                <InlineNote icon={available ? 'circle-check' : undefined} tone={available ? 'info' : 'attention'}>
                  {t(available ? 'dates.free' : 'dates.unavailable', { period: describe(days.arrival, days.departure) })}
                </InlineNote>
              )}
            </div>
            <div className="grid justify-items-start gap-1">
              <Typography as="p" variant="body-sm" className="m-0 text-content-secondary">
                {t('dates.explain')}
              </Typography>
              {mayReserve(may) && !inactive && (
                <Button
                  size="sm"
                  variant="secondary"
                  // Not `disabled`: the button keeps the focus while the earlier operation is tried again.
                  aria-disabled={recovery.running || undefined}
                  onClick={() => {
                    if (!recovery.running) {
                      void navigate({
                        to: '/reservations/new',
                        search: (previous: object) => ({
                          ...previous,
                          arrival: present.end,
                          departure: end.add({ days: 1 }).toString(),
                          sameRoom: present.roomId,
                        }),
                      });
                    }
                  }}
                >
                  {t('dates.next')}
                </Button>
              )}
            </div>
          </KeepFocus>
        )}
      </div>
    </PanelBody>
  );
}
