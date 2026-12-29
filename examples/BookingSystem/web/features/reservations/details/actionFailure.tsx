import { Translated, type LeftFailure } from '../../../shared/panel/failures';
import type { Reservation } from '../read-model';
import { StaySubject } from '../StaySubject';
import type { ActionOutcome } from '../writeOutcome';
import type { PanelAction } from './panelState';

/** The sentence about each action that did not happen, by its button. */
export const FAILED_TITLES: Partial<Record<PanelAction, string>> = {
  confirm: 'reservation.confirmFailed',
  confirmNew: 'reservation.confirmFailed',
  tryConfirm: 'reservation.confirmFailed',
  keepPresent: 'dates.changeFailed',
  reserveAgain: 'reservation.reserveFailed',
  cancel: 'reservation.cancelFailed',
};

/** What the list says about an action whose panel was left; nothing when everything it was to do is done. */
export function failureOf(
  button: string,
  outcome: ActionOutcome,
  { reservation, hotel }: { reservation: Reservation; hotel: NonNullable<LeftFailure['hotel']> },
): LeftFailure | undefined {
  // "Reserve again" is done, but the former reservation could not be cancelled.
  const title =
    outcome.kind !== 'done'
      ? FAILED_TITLES[button as PanelAction]
      : outcome.oldKept
        ? 'reservation.oldKept'
        : undefined;
  if (!title) {
    return undefined;
  }
  const { roomName, start, end } = reservation;

  return {
    title: <Translated id={title} values={{ room: roomName ?? '' }} />,
    subject: <StaySubject end={end} room={roomName} start={start} />,
    hotel,
  };
}
