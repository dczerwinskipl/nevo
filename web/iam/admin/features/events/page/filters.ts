import { userTarget } from '../../../shared/api/scope';
import type { AuditEntry } from '../read-model';
import { type Kind, kinds } from '../rules';
import { HOUR } from './grouping';

const DAY = 24 * HOUR;

export const periods = { week: 7 * DAY, month: 30 * DAY, all: Infinity };

export type Period = keyof typeof periods;

/** How many rows are shown at first, and how many more each time. */
export const PAGE = 50;

export interface EventFilters {
  query: string;
  kind: Kind;
  period: Period;
  limit: number;
}

export const initialFilters: EventFilters = { query: '', kind: 'all', period: 'week', limit: PAGE };

export const isWanted = (
  { action, recordedAt, target }: AuditEntry,
  { kind, period }: EventFilters,
  now: number,
  user?: string,
) =>
  (!user || target === userTarget(user)) &&
  kinds[kind].test(action) &&
  now - Date.parse(recordedAt) < periods[period];
