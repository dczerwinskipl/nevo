import { parseDate, type CalendarDate } from '@internationalized/date';

import type { ReservationView } from '../read-model';

/** The tab and the filters of the list, as the address says them. */
export interface ListAddress {
  view: ReservationView;
  roomId?: string;
  /** The period whose nights the reservations have to share; the last day is not a night. */
  days?: { first: CalendarDate; last: CalendarDate };
}

const VIEWS: Record<string, ReservationView> = { waiting: 'Waiting', past: 'Past' };

function dayOf(value: unknown) {
  try {
    return typeof value === 'string' ? parseDate(value) : undefined;
  } catch {
    return undefined;
  }
}

/** What the address asks for; what it does not say or says wrongly is left out. */
export function listAddressOf(search: object): ListAddress {
  const { view, room, from, to } = search as Partial<Record<'view' | 'room' | 'from' | 'to', unknown>>;
  const first = dayOf(from);
  const last = dayOf(to);

  return {
    view: (typeof view === 'string' && VIEWS[view]) || 'Current',
    roomId: typeof room === 'string' ? room : undefined,
    days: first && last && last.compare(first) > 0 ? { first, last } : undefined,
  };
}

/** The parameters that a change of the address sets; `undefined` takes one out. */
export function searchOf(changes: Partial<ListAddress>) {
  return {
    ...('view' in changes && { view: changes.view === 'Current' ? undefined : changes.view?.toLowerCase() }),
    ...('roomId' in changes && { room: changes.roomId }),
    ...('days' in changes && { from: changes.days?.first.toString(), to: changes.days?.last.toString() }),
  };
}
