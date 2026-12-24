import type { AuditEntry } from '../read-model';
import { isActivity } from '../rules';
import { type EventFilters, isWanted } from './filters';
import { groupEvents, type Happening } from './grouping';
import { matches, type Subject, subjectOf } from './subject';

export interface EventRow extends Happening {
  subject: Subject;
}

/**
 * The rows of the log. Events are chosen before they are grouped, so a row counts only what the
 * filter lets through; a name is looked for in the finished rows, because the log has only ids.
 */
export const happeningsOf = (
  events: readonly AuditEntry[],
  filters: EventFilters,
  {
    about,
    names,
    now,
    user,
  }: {
    about: (entry: AuditEntry) => string[];
    names: Parameters<typeof subjectOf>[1];
    now: number;
    /** Only what is about this user. */
    user?: string;
  },
): EventRow[] =>
  groupEvents(
    events.filter((entry) => isActivity(entry) && isWanted(entry, filters, now, user)),
    about,
  )
    .map((item) => ({ ...item, subject: subjectOf(item.entry, names) }))
    .filter(({ subject }) => matches(subject, filters.query));
