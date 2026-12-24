import { useState } from 'react';

import { useFormat } from '../../../shared/format';
import { useEvents } from '../read-model';
import { useAbout } from '../useAbout';
import { useNames } from '../useNames';
import type { EventFilters } from './filters';
import { happeningsOf } from './happenings';

/** The log as the page shows it: as many rows as asked for, by day. */
export function useHappenings(filters: EventFilters, user?: string) {
  const format = useFormat();
  const events = useEvents();
  const names = useNames();
  const about = useAbout();
  // A period that moved would take rows away from under the reader's eyes.
  const [now] = useState(Date.now);
  const rows = happeningsOf(events.data ?? [], filters, { about, names, now, user });

  return {
    days: [...Map.groupBy(rows.slice(0, filters.limit), ({ entry }) => format.dayHeading(entry.recordedAt))],
    more: rows.length > filters.limit,
    error: events.error,
    pending: events.isPending || names.pending,
    refetch: events.refetch,
  };
}
