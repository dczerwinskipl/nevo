import { getLocalTimeZone, today } from '@internationalized/date';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { PanelBody } from '../../../shared/panel/PanelBody';
import { KeptEntries } from '../../../shared/step/KeptEntries';
import type { StayDays } from '../calendar/choiceOf';
import { useDayText } from '../dayText';

/** Chosen days whose reservation may not be read, or is not there: only what was chosen stays (N8). */
export function UnsavableDates({
  title,
  days,
  notice,
  actions,
}: {
  title: string;
  days: StayDays;
  /** The message about an unfinished operation, above the rest. */
  notice?: ReactNode;
  actions?: ReactNode;
}) {
  const { t } = useTranslation();
  const day = useDayText(today(getLocalTimeZone()));
  const nights = t('reservations.nights', { count: days.departure.compare(days.arrival) });

  return (
    <PanelBody>
      <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
        {notice}
        <KeptEntries
          actions={actions}
          entries={[[t('dates.chosen'), day.range(days.arrival, days.departure) + ', ' + nights]]}
          hint={t('dates.stillHere')}
          title={title}
        />
      </div>
    </PanelBody>
  );
}
