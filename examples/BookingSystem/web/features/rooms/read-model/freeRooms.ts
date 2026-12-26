import type { FreeRoom, Period } from './types';

/** What this rule needs of a reservation. */
export interface Claim {
  roomId: string;
  start: string;
  end: string;
  status: string;
  confirmBy: string | null;
  proposal: (Period & { confirmBy: string }) | null;
}

/** Periods that only touch do not overlap. */
const overlaps = (one: Period, other: Period) => one.start < other.end && other.start < one.end;

/** A confirmed stay holds its room; a hold or a proposal only while its time runs. */
function holds({ status, confirmBy, proposal, ...stay }: Claim, period: Period, now: Date): boolean {
  if (status === 'Cancelled') {
    return false;
  }
  const runs = (until: string | null) => until !== null && Date.parse(until) > now.getTime();

  return (
    ((status === 'Confirmed' || runs(confirmBy)) && overlaps(stay, period)) ||
    (proposal !== null && runs(proposal.confirmBy) && overlaps(proposal, period))
  );
}

export const withoutHeld = (
  rooms: readonly FreeRoom[],
  claims: readonly Claim[],
  period: Period,
  now: Date,
): FreeRoom[] => rooms.filter(({ roomId }) => !claims.some((claim) => claim.roomId === roomId && holds(claim, period, now)));
