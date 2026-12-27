import { getLocalTimeZone, today as todayIn, type CalendarDate } from '@internationalized/date';
import { Typography } from '@nevo/ui';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { localeOf } from '../../../shared/i18n';
import { StayCalendar } from '../calendar/StayCalendar';
import type { ListAddress } from './listAddress';

/** The days of stay: any days, past ones too. */
export function DaysFilter({
  value,
  onChange,
}: {
  value: ListAddress['days'];
  onChange: (days: NonNullable<ListAddress['days']>) => void;
}) {
  const { t, i18n } = useTranslation();
  const [pending, setPending] = useState<CalendarDate | null>(null);

  return (
    <div className="grid gap-2">
      <StayCalendar
        labels={{
          calendar: t('reservations.days'),
          earlier: t('reservations.earlierWeeks'),
          later: t('reservations.laterWeeks'),
          today: t('days.today'),
        }}
        locale={localeOf(i18n.language)}
        onChange={({ arrival, departure }) => onChange({ first: arrival, last: departure })}
        onPending={setPending}
        today={todayIn(getLocalTimeZone())}
        value={value ? { arrival: value.first, departure: value.last } : null}
      />
      {/* Always as high, so that nothing moves under the pressed day. */}
      <Typography aria-live="polite" as="p" className="m-0 min-h-5 text-content-secondary" variant="body-sm">
        {pending ? t('reservations.chooseLastDay') : null}
      </Typography>
    </div>
  );
}
