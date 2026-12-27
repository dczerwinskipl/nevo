import { parseDate, type CalendarDate } from '@internationalized/date';

/** The days of a new stay and for how many people, as the address says them. */
export interface Stay {
  arrival: CalendarDate;
  departure: CalendarDate;
  people: number;
  /** The address names days that cannot be reserved; the days here are then not those that somebody chose. */
  unusable: boolean;
}

export const DEFAULT_PEOPLE = 2;
export const MOST_PEOPLE = 99;

function dayOf(value: unknown) {
  try {
    return typeof value === 'string' ? parseDate(value) : undefined;
  } catch {
    return undefined;
  }
}

/** What the address asks for; days that it does not name or that cannot be reserved are the first night from `first`. */
export function stayOf(search: object, first: CalendarDate): Stay {
  const { arrival, departure, people } = search as Partial<Record<'arrival' | 'departure' | 'people', unknown>>;
  const from = dayOf(arrival);
  const to = dayOf(departure);
  const valid = from && to && from.compare(first) >= 0 && to.compare(from) > 0;

  return {
    arrival: valid ? from : first,
    departure: valid ? to : first.add({ days: 1 }),
    unusable: !valid && (arrival !== undefined || departure !== undefined),
    people:
      typeof people === 'number' && Number.isInteger(people) && people >= 1
        ? Math.min(people, MOST_PEOPLE)
        : DEFAULT_PEOPLE,
  };
}

export const nightsOf = ({ arrival, departure }: Pick<Stay, 'arrival' | 'departure'>) =>
  departure.compare(arrival);
