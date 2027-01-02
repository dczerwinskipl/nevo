import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { useFailureHotel } from '../../../shared/hotel';
import { Translated } from '../../../shared/panel/failures';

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

/** What the list says about an action on a room that did not happen, as after a press of its button. */
function useLostRoom() {
  const failureHotel = useFailureHotel();

  return (title: 'rooms.failedSave' | 'rooms.takeFailed', room: string, hotelId: string) => ({
    title: <Translated id={title} />,
    subject: room,
    hotel: failureHotel(hotelId),
  });
}

/**
 * The unfinished "Save changes" or "Take out of use" of a room. `draft` and `change` are missing where nothing can be
 * done with the room.
 */
export function useRoomRecovery({ name, draft, change }: { name: string; draft?: RoomDraft; change?: RoomChange }) {
  const { t } = useTranslation();
  const read = useReadRoom();
  const lost = useLostRoom();
  const told = (action: 'save' | 'take') => change?.busy !== undefined || change?.failure?.action === action;
  const operations: Recoverable[] = [
    {
      operation: saveRoomOperation,
      action: t('rooms.save'),
      told: told('save'),
      done: (sent: { name: string }) => t('rooms.saved', { room: sent.name }),
      read,
      settled: (sent: { name: string; capacity: number }) => draft?.clearSent(sent),
      failed: change && ((answer, sent: { hotelId: string }) => change.report('save', sent.hotelId, answer)),
      lost: (sent: { hotelId: string }) => lost('rooms.failedSave', name, sent.hotelId),
    },
    {
      operation: takeRoomOperation,
      action: t('rooms.take'),
      told: told('take'),
      done: () => t('rooms.taken', { room: name }),
      read,
      failed: change && ((answer, sent: { hotelId: string }) => change.report('take', sent.hotelId, answer)),
      lost: (sent: { hotelId: string }) => lost('rooms.takeFailed', name, sent.hotelId),
    },
  ];

  return useRecovery(operations);
}

/** The unfinished "Add room". */
export function useAddRoomRecovery(draft: RoomDraft, change: RoomChange) {
  const { t } = useTranslation();
  const read = useReadRoom();
  const lost = useLostRoom();

  return useRecovery([
    {
      operation: addRoomOperation,
      action: t('rooms.add'),
      told: change.busy !== undefined || change.failure?.action === 'save',
      done: (sent: { name: string }) => t('rooms.added', { room: sent.name }),
      read,
      settled: (sent: { name: string; capacity: number }) => draft.clearSent(sent),
      failed: (answer, sent: { hotelId: string }) => change.report('save', sent.hotelId, answer),
      lost: (sent: { hotelId: string; name: string }) => lost('rooms.failedSave', sent.name, sent.hotelId),
    },
  ]);
}
