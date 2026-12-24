import { EmptyState, Typography } from '@nevo/ui';
import { ScrollText } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { HappeningRow } from './HappeningRow';
import type { EventRow } from './useHappenings';

export function EventDays({
  days,
  subjects,
}: {
  days: [day: string, rows: EventRow[]][];
  /** Off when all of them are about the same user. */
  subjects: boolean;
}) {
  const { t } = useTranslation();

  if (days.length === 0) {
    return (
      <EmptyState
        description={t('search.emptyHint')}
        icon={ScrollText}
        title={t('noEvents')}
        variant="pane"
      />
    );
  }

  return (
    <div className="grid grid-cols-1 gap-7">
      {days.map(([day, rows]) => (
        <section className="grid grid-cols-1 gap-1" key={day}>
          <Typography as="h2" variant="title-md">
            {day}
          </Typography>
          <ul className="m-0 list-none divide-y divide-border-subtle p-0">
            {rows.map(({ subject, ...item }) => (
              <HappeningRow item={item} key={item.entry.id} subject={subjects ? subject : undefined} />
            ))}
          </ul>
        </section>
      ))}
    </div>
  );
}
