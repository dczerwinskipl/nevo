import { useMemo, useState } from 'react';

import { useFormat } from '../../../shared/format';
import { useEvents } from '../data';
import { isActivity } from '../rules';
import { useAbout } from '../useAbout';
import { useNames } from '../useNames';
import { type EventFilters, isWanted } from './filters';
import { groupEvents, type Happening } from './grouping';
import { matches, type Subject, subjectOf } from './subject';

export interface EventRow extends Happening {
  subject: Subject;
}

/** The log as the page shows it: filtered, with repeated events in one row, by day. */
export function useHappenings(filters: EventFilters, user?: string) {
  const format = useFormat();
  const events = useEvents();
  const names = useNames();
  const about = useAbout();
  // A period that moved would take rows away from under the reader's eyes.
  const [opened] = useState(Date.now);
  const activity = useMemo(() => (events.data ?? []).filter(isActivity), [events.data]);
  const rows: EventRow[] = groupEvents(
    activity.filter((entry) => isWanted(entry, filters, opened, user)),
    about,
  )
    .map((item) => ({ ...item, subject: subjectOf(item.entry, names) }))
    .filter(({ subject }) => matches(subject, filters.query));

  return {
    days: [...Map.groupBy(rows.slice(0, filters.limit), ({ entry }) => format.dayHeading(entry.recordedAt))],
    more: rows.length > filters.limit,
    error: events.error,
    pending: events.isPending || names.pending,
    refetch: events.refetch,
  };
}
