import { leftText, type ReservationState } from '../read-model';

export type RowStateKey =
  | 'reservations.state.cancelled'
  | 'reservations.state.confirmed'
  | 'reservations.state.unconfirmedLeft'
  | 'reservations.state.unconfirmedRanOut'
  | 'reservations.state.newDatesLeft'
  | 'reservations.state.newDatesRanOut'
  | 'reservations.left';

/** What a row says about its state: a text key, and the time that is left, which alone has a colour. */
export function rowWords(state: ReservationState): { key: RowStateKey; time?: string } {
  if (state.kind === 'cancelled' || state.kind === 'confirmed') {
    return { key: `reservations.state.${state.kind}` };
  }

  return state.left
    ? { key: `reservations.state.${state.kind}Left`, time: leftText(state.left) }
    : { key: `reservations.state.${state.kind}RanOut` };
}
