import type { CalendarDate } from '@internationalized/date';

/** The later "tomorrow" of the local calendar and of UTC, so that the server does not refuse it. */
export function firstArrival(localToday: CalendarDate, utcToday: CalendarDate) {
  return (localToday.compare(utcToday) > 0 ? localToday : utcToday).add({ days: 1 });
}
