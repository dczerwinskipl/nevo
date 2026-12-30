import { stateOf, type Reservation } from '../read-model';

/** Whether the room of a hold that ran out is still free in its days. `unknown`: it cannot be checked. */
export type RoomFree = 'yes' | 'no' | 'unknown' | 'checking';

export type PanelKind =
  | 'unconfirmed'
  | 'ranOut'
  | 'ranOutTaken'
  | 'ranOutRefused'
  | 'ranOutUnchecked'
  | 'ranOutChecking'
  | 'tooLate'
  | 'confirmed'
  | 'ended'
  | 'newDates'
  | 'newDatesRanOut'
  | 'newDatesRanOutTaken'
  | 'newDatesRanOutRefused'
  | 'newDatesRanOutUnchecked'
  | 'newDatesRanOutChecking'
  | 'cancelled';

/** What the panel offers, the first one first. */
export type PanelAction =
  | 'confirm'
  | 'confirmNew'
  | 'tryConfirm'
  | 'reserveAgain'
  | 'check'
  | 'changeDates'
  | 'chooseNewDates'
  | 'keepPresent'
  | 'cancel'
  | 'newInDates';

const ACTIONS: Record<PanelKind, readonly PanelAction[]> = {
  unconfirmed: ['confirm', 'changeDates', 'cancel'],
  ranOut: ['reserveAgain', 'cancel'],
  ranOutTaken: ['tryConfirm', 'cancel'],
  ranOutRefused: ['cancel'],
  ranOutUnchecked: ['check', 'cancel'],
  ranOutChecking: ['cancel'],
  tooLate: ['cancel'],
  confirmed: ['changeDates', 'cancel'],
  ended: [],
  newDates: ['confirmNew', 'keepPresent'],
  newDatesRanOut: ['chooseNewDates', 'keepPresent'],
  newDatesRanOutTaken: ['tryConfirm', 'keepPresent'],
  newDatesRanOutRefused: ['keepPresent'],
  newDatesRanOutUnchecked: ['check', 'keepPresent'],
  newDatesRanOutChecking: ['chooseNewDates', 'keepPresent'],
  cancelled: ['newInDates'],
};

export interface PanelFacts {
  now: number;
  /** `yyyy-MM-dd` in UTC, as the domain counts days. */
  today: string;
  /** The first day a new stay can begin, `yyyy-MM-dd`. */
  firstArrival: string;
  free: RoomFree;
  /** The server refused to confirm this hold or proposal because its time is over. It no longer has the room. */
  confirmRefused?: boolean;
}

/** The hold or proposal ran out, and it still matters who has the room. */
export function needsFreeRoom(reservation: Reservation, { now, today }: Pick<PanelFacts, 'now' | 'today'>) {
  const state = stateOf(reservation, now);

  return (
    (state.kind === 'unconfirmed' && state.left === 0 && reservation.start > today) ||
    (state.kind === 'newDates' && state.left === 0)
  );
}

function kindOf(reservation: Reservation, { now, today, free, confirmRefused }: PanelFacts): PanelKind {
  const state = stateOf(reservation, now);
  if (state.kind === 'cancelled') {
    return 'cancelled';
  }
  if (state.kind === 'confirmed') {
    return reservation.end <= today ? 'ended' : 'confirmed';
  }
  if (state.kind === 'newDates') {
    if (state.left) {
      return 'newDates';
    }
    return {
      yes: 'newDatesRanOut',
      no: confirmRefused ? 'newDatesRanOutRefused' : 'newDatesRanOutTaken',
      unknown: 'newDatesRanOutUnchecked',
      checking: 'newDatesRanOutChecking',
    }[free] as PanelKind;
  }
  if (state.left) {
    return 'unconfirmed';
  }
  if (reservation.start <= today) {
    return 'tooLate';
  }

  return {
    yes: 'ranOut',
    no: confirmRefused ? 'ranOutRefused' : 'ranOutTaken',
    unknown: 'ranOutUnchecked',
    checking: 'ranOutChecking',
  }[free] as PanelKind;
}

export function panelStateOf(reservation: Reservation, facts: PanelFacts) {
  const kind = kindOf(reservation, facts);
  const actions = ACTIONS[kind].filter(
    (action) => action !== 'newInDates' || reservation.start >= facts.firstArrival,
  );

  return { kind, actions };
}
