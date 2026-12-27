import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useRef, useState } from 'react';

import { reservationsKey } from '../../reservations/read-model';
import { freeRoomsKey, roomsKey, type Room } from '../read-model';
import { refusalOf, type RoomRefusal } from './roomRefusal';

export interface RoomActionFailure {
  action: 'save' | 'take';
  kind: RoomRefusal | 'unread';
}

/**
 * One action on a room at a time: what is under way, why it did not happen, and the room list read again afterwards.
 */
export function useRoomChange() {
  const queries = useQueryClient();
  const { mutateAsync } = useMutation({ mutationFn: (write: () => Promise<void>) => write(), networkMode: 'always' });
  const [busy, setBusy] = useState<'save' | 'take'>();
  const [failure, setFailure] = useState<RoomActionFailure>();
  const sending = useRef(false);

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
    readAgain,
    /** Puts a done change into the cached room list before the refetch finishes, so the former state does not flash. */
    show: (hotelId: string, change: (rooms: readonly Room[]) => readonly Room[]) =>
      queries.setQueryData<readonly Room[]>(roomsKey(hotelId), (rooms) => rooms && change(rooms)),
    /** Sends the action unless another one is already under way. */
    async send(action: 'save' | 'take', write: () => Promise<void>): Promise<RoomRefusal | 'done' | undefined> {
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
    answered(failed?: RoomActionFailure) {
      sending.current = false;
      setBusy(undefined);
      setFailure(failed);
    },
    /** After a done action: shows an unread message when only the reading afterwards fails. */
    async read(hotelId: string, action: 'save' | 'take') {
      if (!(await readAgain(hotelId))) {
        setFailure({ action, kind: 'unread' });
      }
    },
    /** Retries only the reading after "Done, but the present state could not be read". */
    async readOnly(hotelId: string) {
      const read = await readAgain(hotelId);
      if (read) {
        setFailure(undefined);
      }

      return read;
    },
  };
}

export type RoomChange = ReturnType<typeof useRoomChange>;
