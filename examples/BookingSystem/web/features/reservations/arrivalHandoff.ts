/**
 * State carried into the panel of a reservation after holding it from the summary, from "Reserve again", or from
 * "Change dates". Only "Reserve again" has a former reservation (`oldKept`); only a first hold has `room`.
 */
export interface JustHeld {
  id: string;
  oldKept?: boolean;
  room?: string;
  /** Somebody changed the reservation while proposing new dates. */
  changed?: boolean;
  /** New dates were held, but the reading after it failed. */
  unreadSince?: number;
}

/**
 * One-shot handoff used when returning to an existing reservation panel history entry via `history.back()`,
 * where router location state belongs to the earlier entry and cannot be passed directly.
 */
let pending: JustHeld | undefined;

export function handOffArrival(arrival: JustHeld) {
  pending = arrival;
}

export function takeArrivalHandoff(reservationId: string): JustHeld | undefined {
  if (pending?.id !== reservationId) {
    return undefined;
  }
  const taken = pending;
  pending = undefined;

  return taken;
}
