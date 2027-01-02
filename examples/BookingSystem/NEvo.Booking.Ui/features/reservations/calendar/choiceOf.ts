import type { CalendarDate } from '@internationalized/date';

export interface StayDays {
  arrival: CalendarDate;
  departure: CalendarDate;
}

/**
 * What a second press means. The range calendar gives the two days in their order, so the day pressed second is told
 * apart by the arrival that was waiting: on it, or before it, the arrival is chosen again. A day that was dragged is
 * not a second press: the calendar holds the other end, which stays where it is.
 */
export function choiceOf(
  { start, end }: { start: CalendarDate; end: CalendarDate },
  waiting: CalendarDate | null,
  dragged = false,
): { period: StayDays } | { arrival: CalendarDate } {
  return start.compare(end) === 0 || (!dragged && waiting?.compare(end) === 0)
    ? { arrival: start }
    : { period: { arrival: start, departure: end } };
}
