import { useQueryClient } from '@tanstack/react-query';
import { useRef, useState } from 'react';

import type { Answer } from '../../../shared/api/answer';
import { Translated } from '../../../shared/panel/failures';
import { useStepAnswer, type Press } from '../../../shared/panel/useStepAnswer';
import type { Settled } from '../../../shared/step/operation';
import { roomsKey } from '../../rooms/read-model';
import { HOTELS_KEY, type Hotel } from '../read-model';
import type { HotelReview } from './hotelNotice';
import { refusalOf, type Failure, type Refusal } from './hotelRefusal';

interface Refused {
  failed?: Failure;
  /** Says a refused field at the field. */
  atField?: () => void;
}

/**
 * One action on a hotel at a time: what is under way, why it did not happen, and the list read again afterwards, so
 * that a name is at once everywhere. `busy` ends with the answer, not with the reading.
 */
export function useHotelChange({ changedSinceSeen = false }: { changedSinceSeen?: boolean } = {}) {
  const queries = useQueryClient();
  const [busy, setBusy] = useState<string>();
  const [failure, setFailure] = useState<Failure>();
  const [conflicts, setConflicts] = useState(0);
  // A restored draft of a name that was changed meanwhile is compared like after a conflict (N9).
  const [reviewing, setReviewing] = useState<HotelReview | undefined>(changedSinceSeen ? 'changed' : undefined);
  // Also for a second press before the next rendering.
  const sending = useRef(false);
  /** The version a repeated operation was answered with; of the latest press. */
  const repeated = useRef<string | null>(undefined);
  const press = useStepAnswer<Refused>('hotel', ({ failed, atField }, rebuilt) => {
    if (failed?.kind === 'changed') {
      setConflicts((count) => count + 1);
    }
    if (failed?.kind === 'changed' || failed?.kind === 'named') {
      setReviewing(failed.kind);
    } else if (!failed || failed.kind === 'unread') {
      setReviewing(undefined);
    }
    // A panel that was built again has not what was typed, so there the failure stands above the button.
    if (atField && !rebuilt) {
      atField();
      setFailure(undefined);
    } else {
      setFailure(failed);
    }
  });
  const under = useRef<{ pressed: Press<Refused>; hotel: string }>(undefined);

  /** Whether the list could be read. */
  const readAgain = () =>
    queries.refetchQueries({ queryKey: HOTELS_KEY }, { throwOnError: true }).then(
      () => true,
      () => false,
    );

  return {
    busy,
    failure,
    /** How often somebody else's change refused an action here: a question asked before the latest one closes. */
    conflicts,
    /** Somebody else changed or named the hotel: until an action is done or `dismiss`. */
    reviewing,
    /** Takes the message and the comparison away: the user has settled it. */
    dismiss: () => {
      setFailure(undefined);
      setReviewing(undefined);
    },
    readAgain,
    /** Says a refusal that "Try again" was answered with, and reads what it is about. */
    report(action: string, answer: Answer) {
      const kind = refusalOf(answer);
      if (kind === 'done') {
        return;
      }
      if (kind === 'changed') {
        setConflicts((count) => count + 1);
        setReviewing('changed');
      }
      setFailure({ action, kind });
      void readAgain();
    },
    /** The number of rooms is not what the screen shows. */
    readRooms: (hotelId: string) => void queries.invalidateQueries({ queryKey: roomsKey(hotelId) }),
    /** The name of the hotel in the cached list, if it is there. */
    hotelNamed: (hotelId: string) =>
      queries.getQueryData<readonly Hotel[]>(HOTELS_KEY)?.find((one) => one.hotelId === hotelId)?.name,
    /** The version of the hotel in the cached list, if it is there. */
    hotelVersion: (hotelId: string) =>
      queries.getQueryData<readonly Hotel[]>(HOTELS_KEY)?.find((one) => one.hotelId === hotelId)?.version,
    /** Whether the list, read now, has the hotel with this name. */
    async hasName(hotelId: string, name: string) {
      return (
        (await readAgain()) &&
        !!queries.getQueryData<readonly Hotel[]>(HOTELS_KEY)?.some((one) => one.hotelId === hotelId && one.name === name)
      );
    },
    /** Puts a done change into the list before it is read, so the former state does not show again. */
    show: (change: (hotels: readonly Hotel[]) => readonly Hotel[]) =>
      queries.setQueryData<readonly Hotel[]>(HOTELS_KEY, (hotels) => hotels && change(hotels)),
    /** The version of the answer when the latest press repeated an unfinished operation and it is done. */
    repeatedAs: () => repeated.current,
    /** Whether the panel was left since the action that is under way was pressed. */
    left: () => under.current?.pressed.left() ?? false,
    /**
     * Sends the action, unless another one is under way. The answer: `done` or why not. `hotel`: what the hotel is
     * called now.
     */
    async send(
      action: string,
      hotel: string,
      write: () => Promise<Settled<unknown> | undefined>,
    ): Promise<Refusal | 'done' | undefined> {
      if (sending.current) {
        return undefined;
      }
      sending.current = true;
      under.current = { pressed: press(), hotel };
      setBusy(action);
      setFailure(undefined);
      const settled = await write();
      repeated.current = settled?.repeated && settled.answer.kind === 'done' ? settled.answer.version : undefined;
      if (!settled) {
        sending.current = false;
        setBusy(undefined);

        return undefined;
      }

      return refusalOf(settled.answer);
    },
    /**
     * The answer is here, with a message when there is something to say. `atField`: says a refused field there instead
     * of above the button.
     */
    answered(failed?: Failure, atField?: () => void) {
      sending.current = false;
      setBusy(undefined);
      if (!under.current) {
        return;
      }
      const { pressed, hotel } = under.current;
      const title = <Translated id={failed?.action === 'delete' ? 'hotels.deleteFailed' : 'hotels.saveFailed'} />;
      pressed.answer({ failed, atField }, failed && failed.kind !== 'unread' ? { title, subject: hotel } : undefined);
    },
    /** After a done action: says so at its button when only the reading fails. */
    async read(action: string) {
      const read = await readAgain();
      if (!read) {
        setFailure({ action, kind: 'unread' });
      }

      return read;
    },
    /**
     * Reads the list again for the message about a failed reading. Whether the answer may change what is open: it could
     * be read, the panel was not left since and no other action was pressed.
     */
    async readOnly() {
      const pressed = press();
      const read = await readAgain();
      // Another action was pressed meanwhile: what it says stays, and it decides what is open.
      if (pressed.overtaken()) {
        pressed.drop();

        return false;
      }
      const stayed = read && !pressed.left();
      // To the step that is open, also one that was built again. Nothing when it was left.
      pressed.answer({ failed: read ? undefined : failure });

      return stayed;
    },
  };
}

export type HotelChange = ReturnType<typeof useHotelChange>;
