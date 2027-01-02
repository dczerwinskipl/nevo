import { useQueryClient } from '@tanstack/react-query';
import { useRef, useState } from 'react';

import type { Answer } from '../../../shared/api/answer';
import { useHotel, useHotelLabel } from '../../../shared/hotel';
import { Translated, type LeftFailure } from '../../../shared/panel/failures';
import { useStepAnswer, type Press } from '../../../shared/panel/useStepAnswer';
import type { Settled } from '../../../shared/step/operation';
import { reservationsKey } from '../../reservations/read-model';
import { freeRoomsKey, roomsKey, type Room } from '../read-model';
import { refusalOf, type RoomRefusal } from './roomRefusal';

export interface RoomActionFailure {
  action: 'save' | 'take';
  kind: RoomRefusal | 'unread';
}

interface Refused {
  failed?: RoomActionFailure;
  /** Says a refused field at the field. */
  atField?: () => void;
}

/**
 * One action on a room at a time: what is under way, why it did not happen, and the room list read again afterwards.
 */
export function useRoomChange({ changedSinceSeen = false }: { changedSinceSeen?: boolean } = {}) {
  const queries = useQueryClient();
  const [busy, setBusy] = useState<'save' | 'take'>();
  const [failure, setFailure] = useState<RoomActionFailure>();
  const [conflicts, setConflicts] = useState(0);
  // A restored draft of a room that was changed meanwhile is compared like after a conflict (N9).
  const [reviewing, setReviewing] = useState(changedSinceSeen);
  const sending = useRef(false);
  /** The version a repeated operation was answered with; of the latest press. */
  const repeated = useRef<string | null>(undefined);
  const press = useStepAnswer<Refused>('room', ({ failed, atField }, rebuilt) => {
    if (failed?.kind === 'changed') {
      setConflicts((count) => count + 1);
      setReviewing(true);
    } else if (!failed || failed.kind === 'unread') {
      setReviewing(false);
    }
    // A panel that was built again has not what was typed, so there the failure stands above the button.
    if (atField && !rebuilt) {
      atField();
      setFailure(undefined);
    } else {
      setFailure(failed);
    }
  });
  const under = useRef<{ pressed: Press<Refused>; about: Omit<LeftFailure, 'title'> }>(undefined);
  const { name: hotelName } = useHotel();
  const hotelLabel = useHotelLabel();

  /** Refetches the rooms of the hotel and invalidates dependent caches. Whether the room list could be read. */
  const readAgain = (hotelId: string) => {
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
    void queries.invalidateQueries({ queryKey: reservationsKey(hotelId) });

    return queries.refetchQueries({ queryKey: roomsKey(hotelId) }, { throwOnError: true }).then(
      () => true,
      () => false,
    );
  };

  return {
    busy,
    failure,
    /** How often somebody else's change refused an action here: a question asked before the latest one closes. */
    conflicts,
    /** Somebody else changed the room: until an action is done or `dismiss`. */
    reviewing,
    /** Takes the message and the comparison away: the user has settled it. */
    dismiss: () => {
      setFailure(undefined);
      setReviewing(false);
    },
    readAgain,
    /** Says a refusal that "Try again" was answered with, and reads what it is about. */
    report(action: 'save' | 'take', hotelId: string, answer: Answer) {
      const kind = refusalOf(answer);
      if (kind === 'done') {
        return;
      }
      if (kind === 'changed') {
        setConflicts((count) => count + 1);
        setReviewing(true);
      }
      setFailure({ action, kind });
      void readAgain(hotelId);
    },
    /** Puts a done change into the cached room list before the refetch finishes, so the former state does not flash. */
    show: (hotelId: string, change: (rooms: readonly Room[]) => readonly Room[]) =>
      queries.setQueryData<readonly Room[]>(roomsKey(hotelId), (rooms) => rooms && change(rooms)),
    /** The version of the answer when the latest press repeated an unfinished operation and it is done. */
    repeatedAs: () => repeated.current,
    /** The version of the room in the cached list, if it is there. */
    version: (hotelId: string, roomId: string) =>
      queries.getQueryData<readonly Room[]>(roomsKey(hotelId))?.find((room) => room.roomId === roomId)?.version,
    /** Whether the panel was left since the action that is under way was pressed. */
    left: () => under.current?.pressed.left() ?? false,
    /** Sends the action unless another one is already under way. `room`: what it is about, as it is called now. */
    async send(
      action: 'save' | 'take',
      room: { hotelId: string; name: string },
      write: () => Promise<Settled<unknown> | undefined>,
    ): Promise<RoomRefusal | 'done' | undefined> {
      if (sending.current) {
        return undefined;
      }
      sending.current = true;
      under.current = {
        pressed: press(),
        about: {
          subject: room.name,
          hotel: { id: room.hotelId, name: hotelLabel(room.hotelId, hotelName) },
        },
      };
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
    /** The answer is here. `atField`: says a refused field there instead of above the button. */
    answered(failed?: RoomActionFailure, atField?: () => void) {
      sending.current = false;
      setBusy(undefined);
      if (!under.current) {
        return;
      }
      const { pressed, about } = under.current;
      const title = <Translated id={failed?.action === 'take' ? 'rooms.takeFailed' : 'rooms.failedSave'} />;
      pressed.answer({ failed, atField }, failed && failed.kind !== 'unread' ? { ...about, title } : undefined);
    },
    /** After a done action: shows an unread message when only the reading afterwards fails. */
    async read(hotelId: string, action: 'save' | 'take') {
      const read = await readAgain(hotelId);
      if (!read) {
        setFailure({ action, kind: 'unread' });
      }

      return read;
    },
    /**
     * Retries only the reading after "Done, but the present state could not be read". Whether the answer may change what
     * is open: it could be read, the panel was not left since and no other action was pressed.
     */
    async readOnly(hotelId: string) {
      const pressed = press();
      const read = await readAgain(hotelId);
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

export type RoomChange = ReturnType<typeof useRoomChange>;
