import { stateOf, type Reservation } from '../read-model';

/** Whether the room of a hold that ran out is still free in its days. `unknown`: it cannot be checked. */
export type RoomFree = 'yes' | 'no' | 'unknown' | 'checking';

export type PanelKind =
  | 'unconfirmed'
  | 'ranOut'
  | 'ranOutTaken'
  | 'ranOutUnchecked'
  | 'ranOutChecking'
  | 'tooLate'
  | 'confirmed'
  | 'ended'
  | 'newDates'
  | 'newDatesRanOut'
  | 'cancelled';

/** What the panel offers, the first one first. */
export type PanelAction = 'confirm' | 'tryConfirm' | 'reserveAgain' | 'check' | 'changeDates' | 'cancel' | 'newInDates';

const ACTIONS: Record<PanelKind, readonly PanelAction[]> = {
  unconfirmed: ['confirm', 'changeDates', 'cancel'],
  ranOut: ['reserveAgain', 'cancel'],
  ranOutTaken: ['tryConfirm', 'cancel'],
  ranOutUnchecked: ['check', 'cancel'],
  ranOutChecking: ['cancel'],
  tooLate: ['cancel'],
  confirmed: ['changeDates', 'cancel'],
  ended: [],
  // Their actions are those of a change of dates.
  newDates: [],
  newDatesRanOut: [],
  cancelled: ['newInDates'],
};

export interface PanelFacts {
  now: number;
  /** `yyyy-MM-dd` in UTC, as the domain counts days. */
  today: string;
  /** The first day a new stay can begin, `yyyy-MM-dd`. */
  firstArrival: string;
  free: RoomFree;
}

/** The hold ran out, and the day of arrival still allows to do something about it: then it matters who has the room. */
export function needsFreeRoom(reservation: Reservation, { now, today }: Pick<PanelFacts, 'now' | 'today'>) {
  const state = stateOf(reservation, now);

  return state.kind === 'unconfirmed' && state.left === 0 && reservation.start > today;
}

function kindOf(reservation: Reservation, { now, today, free }: PanelFacts): PanelKind {
  const state = stateOf(reservation, now);
  if (state.kind === 'cancelled') {
    return 'cancelled';
  }
  if (state.kind === 'confirmed') {
    return reservation.end <= today ? 'ended' : 'confirmed';
  }
  if (state.kind === 'newDates') {
    return state.left ? 'newDates' : 'newDatesRanOut';
  }
  if (state.left) {
    return 'unconfirmed';
  }
  if (reservation.start <= today) {
    return 'tooLate';
  }

  return { yes: 'ranOut', no: 'ranOutTaken', unknown: 'ranOutUnchecked', checking: 'ranOutChecking' }[free] as PanelKind;
}

export function panelStateOf(reservation: Reservation, facts: PanelFacts) {
  const kind = kindOf(reservation, facts);
  const actions = ACTIONS[kind].filter(
    (action) => action !== 'newInDates' || reservation.start >= facts.firstArrival,
  );

  return { kind, actions };
}
