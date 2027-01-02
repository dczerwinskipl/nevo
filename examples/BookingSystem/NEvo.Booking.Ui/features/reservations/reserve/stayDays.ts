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

/** The parameters of the address that belong to a new reservation, as the route checks them. */
export interface StaySearch {
  arrival?: string;
  departure?: string;
  people?: number;
  stayRoom?: string;
  /** The room of the reservation that is being made once more. */
  sameRoom?: string;
}

const textOf = (value: unknown) => (typeof value === 'string' ? value : undefined);

/** Days that are no days stay as they were said: `stayOf` then says that they cannot be used. */
export function staySearch(raw: Record<string, unknown>): StaySearch {
  const { arrival, departure, people, stayRoom, sameRoom } = raw;
  const said = (value: unknown) => (value === undefined ? undefined : String(value));

  return {
    ...('arrival' in raw && { arrival: said(arrival) }),
    ...('departure' in raw && { departure: said(departure) }),
    ...('people' in raw && { people: typeof people === 'number' ? people : undefined }),
    ...('stayRoom' in raw && { stayRoom: textOf(stayRoom) }),
    ...('sameRoom' in raw && { sameRoom: textOf(sameRoom) }),
  };
}

/** What the address asks for; days that it does not name or that cannot be reserved are the first night from `first`. */
export function stayOf(search: object, first: CalendarDate): Stay {
  // Any parameters may be handed in; each of the three is checked below.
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
