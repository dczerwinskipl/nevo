import type { CalendarDate } from '@internationalized/date';

export interface StayDays {
  arrival: CalendarDate;
  departure: CalendarDate;
}

/**
 * What a second press means. The range calendar gives the two days in their order, so the day pressed second is told
 * apart by the arrival that was waiting: on it, or before it, the arrival is chosen again.
 */
export function choiceOf(
  { start, end }: { start: CalendarDate; end: CalendarDate },
  waiting: CalendarDate | null,
): { period: StayDays } | { arrival: CalendarDate } {
  return start.compare(end) === 0 || waiting?.compare(end) === 0
    ? { arrival: start }
    : { period: { arrival: start, departure: end } };
}
