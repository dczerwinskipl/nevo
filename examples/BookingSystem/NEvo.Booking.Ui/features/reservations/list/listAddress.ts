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

/** The parameters of the address that the list reads, as the route checks them. */
export interface ListSearch {
  view?: 'waiting' | 'past';
  room?: string;
  from?: string;
  to?: string;
}

const textOf = (value: unknown) => (typeof value === 'string' ? value : undefined);

/** A wrong value is there without a value, so that it does not come back from the address. */
export function listSearch(raw: Record<string, unknown>): ListSearch {
  const { view, room, from, to } = raw;

  return {
    ...('view' in raw && { view: view === 'waiting' || view === 'past' ? view : undefined }),
    ...('room' in raw && { room: textOf(room) }),
    ...('from' in raw && { from: dayOf(from)?.toString() }),
    ...('to' in raw && { to: dayOf(to)?.toString() }),
  };
}

const WORDS = { Current: undefined, Waiting: 'waiting', Past: 'past' } as const;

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
export function searchOf(changes: Partial<ListAddress>): ListSearch {
  return {
    ...('view' in changes && { view: changes.view && WORDS[changes.view] }),
    ...('roomId' in changes && { room: changes.roomId }),
    ...('days' in changes && { from: changes.days?.first.toString(), to: changes.days?.last.toString() }),
  };
}
