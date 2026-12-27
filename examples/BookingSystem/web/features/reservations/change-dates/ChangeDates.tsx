import { getLocalTimeZone, parseDate, today, type CalendarDate } from '@internationalized/date';
import { Alert, Button, InlineNote, Typography } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { localeOf } from '../../../shared/i18n';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { mayReserve } from '../../../shared/rights';
import { firstArrival } from '../arrivalDays';
import { StayCalendar } from '../calendar/StayCalendar';
import { useDayText } from '../dayText';
import type { Reservation } from '../read-model';
import { useNewDates } from './useNewDates';

export function ChangeDates({ reservation: row }: { reservation: Reservation }) {
  const { t, i18n } = useTranslation();
  const { may } = useHotel();
  const navigate = useNavigate();
  const local = today(getLocalTimeZone());
  const first = firstArrival(local, today('UTC'));
  const day = useDayText(local);
  const describe = (start: CalendarDate, end: CalendarDate) =>
    day.range(start, end) + ', ' + t('reservations.nights', { count: end.compare(start) });
  const start = parseDate(row.start);
  const end = parseDate(row.end);
  const {
    blocked,
    days,
    pending,
    setPending,
    check,
    checkForbidden,
    inactive,
    holding,
    ending,
    free,
    disabled,
    change,
    hold: submit,
  } = useNewDates(row);
  const hold = {
    id: 'hold',
    label: t('dates.hold'),
    disabled,
    onPress: submit,
  };
  const barMessage =
    ending === 'failed' ? (
      <Alert role="alert" tone="danger" title={t('dates.failed')}>
        {t('dates.unchanged')}
      </Alert>
    ) : ending === 'late' ? (
      <Alert role="alert" tone="danger" title={t('reservations.earliestArrival', { day: day.short(first) })} />
    ) : ending === 'forbidden' ? (
      <Alert role="alert" tone="danger" title={t('noLongerAllowed.title')}>
        {t('noLongerAllowed.hint')}
      </Alert>
    ) : undefined;
  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[hold]}
          busy={holding ? 'hold' : undefined}
          message={barMessage ? { action: 'hold', content: barMessage } : undefined}
        />
      }
    >
      <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
        <div>
          <Typography as="h3" variant="title-md" className="m-0 break-words">
            {row.roomName ?? t('reservations.noName')}
          </Typography>
          <Typography as="p" variant="body-sm" className="m-0 text-content-secondary">
            {t('dates.now')} {describe(start, end)}
          </Typography>
        </div>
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
          onChange={change}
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
          ) : check.isFetching ? (
            <InlineNote>{t('dates.checking')}</InlineNote>
          ) : checkForbidden ? (
            <Alert role="alert" tone="danger" title={t('noLongerAllowed.title')}>
              {t('noLongerAllowed.hint')}
            </Alert>
          ) : check.isError ? (
            <Alert
              tone="danger"
              title={t('dates.unknown')}
              actions={
                <Button variant="secondary" size="sm" onClick={() => void check.refetch()}>
                  {t('retry')}
                </Button>
              }
            >
              {t('dates.notHeld', { dates: day.range(days.arrival, days.departure) })}
            </Alert>
          ) : (
            <InlineNote icon={free ? 'circle-check' : undefined} tone={free ? 'info' : 'attention'}>
              {t(free ? 'dates.free' : 'dates.unavailable', { period: describe(days.arrival, days.departure) })}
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
              onClick={() =>
                void navigate({
                  to: '/reservations/new',
                  search: ((previous: object) => ({
                    ...previous,
                    arrival: row.end,
                    departure: end.add({ days: 1 }).toString(),
                    sameRoom: row.roomId,
                  })) as never,
                })
              }
            >
              {t('dates.next')}
            </Button>
          )}
        </div>
      </div>
    </PanelBody>
  );
}
