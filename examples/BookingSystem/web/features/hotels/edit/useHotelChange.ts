import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useRef, useState } from 'react';

import { roomsKey } from '../../rooms/read-model';
import { HOTELS_KEY, type Hotel } from '../read-model';
import { refusalOf, type Refusal } from './hotelRefusal';

export interface Failure {
  /** The button the message stands above. */
  action: string;
  kind: Refusal | 'unread';
}

/**
 * One action on a hotel at a time: what is under way, why it did not happen, and the list read again afterwards, so
 * that a name is at once everywhere. `busy` ends with the answer, not with the reading.
 */
export function useHotelChange() {
  const queries = useQueryClient();
  // A mutation, so that an ended sign-in starts again. It does not wait for the browser to say it is online.
  const { mutateAsync } = useMutation({ mutationFn: (write: () => Promise<void>) => write(), networkMode: 'always' });
  const [busy, setBusy] = useState<string>();
  const [failure, setFailure] = useState<Failure>();
  // Also for a second press before the next rendering.
  const sending = useRef(false);

  /** Whether the list could be read. */
  const readAgain = () =>
    queries.refetchQueries({ queryKey: HOTELS_KEY }, { throwOnError: true }).then(
      () => true,
      () => false,
    );

  return {
    busy,
    failure,
    readAgain,
    /** The number of rooms is not what the screen shows. */
    readRooms: (hotelId: string) => void queries.invalidateQueries({ queryKey: roomsKey(hotelId) }),
    /** The name of the hotel in the cached list, if it is there. */
    hotelNamed: (hotelId: string) =>
      queries.getQueryData<readonly Hotel[]>(HOTELS_KEY)?.find((one) => one.hotelId === hotelId)?.name,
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
    /** Sends the action, unless another one is under way. The answer: `done` or why not. */
    async send(action: string, write: () => Promise<void>): Promise<Refusal | 'done' | undefined> {
      if (sending.current) {
        return undefined;
      }
      sending.current = true;
      setBusy(action);
      setFailure(undefined);
      try {
        await mutateAsync(write);
        return 'done';
      } catch (error) {
        return refusalOf(error);
      }
    },
    /** The answer is here, with a message when there is something to say. */
    answered(failed?: Failure) {
      sending.current = false;
      setBusy(undefined);
      setFailure(failed);
    },
    /** After a done action: says so at its button when only the reading fails. */
    async read(action: string) {
      if (!(await readAgain())) {
        setFailure({ action, kind: 'unread' });
      }
    },
    /** Reads the list again for the message about a failed reading. Whether it could be read. */
    async readOnly() {
      const read = await readAgain();
      if (read) {
        setFailure(undefined);
      }

      return read;
    },
  };
}

export type HotelChange = ReturnType<typeof useHotelChange>;
