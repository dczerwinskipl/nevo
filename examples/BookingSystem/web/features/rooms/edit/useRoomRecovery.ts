import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { useRecovery, type Recoverable } from '../../../shared/step/useRecovery';
import { roomsKey, type Room } from '../read-model';
import { addRoomOperation, saveRoomOperation, takeRoomOperation } from './operations';
import type { RoomChange } from './useRoomChange';
import type { RoomDraft } from './useRoomDraft';

/** Reads the rooms again; the present version of this one. */
function useReadRoom() {
  const queries = useQueryClient();

  return async ({ hotelId, roomId }: { hotelId: string; roomId: string }) => {
    await queries.invalidateQueries({ queryKey: roomsKey(hotelId) });

    return queries.getQueryData<readonly Room[]>(roomsKey(hotelId))?.find((room) => room.roomId === roomId)?.version;
  };
}

/**
 * The unfinished "Save changes" or "Take out of use" of a room. `offered`: which of the two buttons the panel has.
 * `draft` and `change` are missing where the room is out of use and nothing can be done.
 */
export function useRoomRecovery({
  name,
  draft,
  change,
  offered = { save: false, take: false },
}: {
  name: string;
  draft?: RoomDraft;
  change?: RoomChange;
  offered?: { save: boolean; take: boolean };
}) {
  const { t } = useTranslation();
  const read = useReadRoom();
  const operations: Recoverable[] = [
    {
      operation: saveRoomOperation,
      action: t('rooms.save'),
      offered: offered.save,
      done: (sent: { name: string }) => t('rooms.saved', { room: sent.name }),
      read,
      settled: (sent: { name: string; capacity: number }) => draft?.clearSent(sent),
      failed: (answer, sent: { hotelId: string }) => change?.report('save', sent.hotelId, answer),
    },
    {
      operation: takeRoomOperation,
      action: t('rooms.take'),
      offered: offered.take,
      done: () => t('rooms.taken', { room: name }),
      read,
      failed: (answer, sent: { hotelId: string }) => change?.report('take', sent.hotelId, answer),
    },
  ];

  return useRecovery(operations);
}

/** The unfinished "Add room". */
export function useAddRoomRecovery(draft: RoomDraft, change: RoomChange) {
  const { t } = useTranslation();
  const read = useReadRoom();

  return useRecovery([
    {
      operation: addRoomOperation,
      action: t('rooms.add'),
      done: (sent: { name: string }) => t('rooms.added', { room: sent.name }),
      read,
      settled: (sent: { name: string; capacity: number }) => draft.clearSent(sent),
      failed: (answer, sent: { hotelId: string }) => change.report('save', sent.hotelId, answer),
    },
  ]);
}
