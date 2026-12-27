import { parseDate } from '@internationalized/date';

import type { Reservation } from '../read-model';

/** The nights of a period, `yyyy-MM-dd`, the end not included. */
function nightsBetween(start: string, end: string) {
  const nights: string[] = [];
  for (let day = parseDate(start); day.toString() < end; day = day.add({ days: 1 })) {
    nights.push(day.toString());
  }

  return nights;
}

/**
 * The nights of the room that other reservations have: confirmed ones, and unconfirmed ones and new dates whose time
 * still runs. An estimate: the clock of this computer decides what ran out.
 */
export function takenNights(rows: readonly Reservation[], ownId: string, now: number): ReadonlySet<string> {
  const runs = (until: string | null) => until !== null && Date.parse(until) > now;

  return new Set(
    rows
      .filter((row) => row.reservationId !== ownId && row.status !== 'Cancelled')
      .flatMap((row) => [
        ...(row.status === 'Confirmed' || runs(row.confirmBy) ? nightsBetween(row.start, row.end) : []),
        ...(row.proposal && runs(row.proposal.confirmBy) ? nightsBetween(row.proposal.start, row.proposal.end) : []),
      ]),
  );
}
