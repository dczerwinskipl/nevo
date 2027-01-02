import { useTranslation } from 'react-i18next';

import { useFailureHotel } from '../../../shared/hotel';
import { Translated } from '../../../shared/panel/failures';
import { useRecovery, type Recoverable } from '../../../shared/step/useRecovery';
import { saveRoomOperation, takeRoomOperation } from '../operations';
import { useAfterRoomChange } from '../read-model';
import type { RoomStep } from '../roomStep';
import type { RoomDraft } from '../useRoomDraft';

/**
 * The unfinished "Save changes" or "Take out of use" of a room. `draft` and `stepState` are missing where nothing can
 * be done with the room.
 */
export function useRoomRecovery({
  name,
  draft,
  stepState,
}: {
  name: string;
  draft?: RoomDraft;
  stepState?: RoomStep;
}) {
  const { t } = useTranslation();
  const { readAgain, version } = useAfterRoomChange();
  const failureHotel = useFailureHotel();
  const read = async ({ hotelId, roomId }: { hotelId: string; roomId: string }) => {
    await readAgain(hotelId);

    return version(hotelId, roomId);
  };
  const lost = (title: 'rooms.failedSave' | 'rooms.takeFailed', room: string, hotelId: string) => ({
    title: <Translated id={title} />,
    subject: room,
    hotel: failureHotel(hotelId),
  });
  const told = (action: 'save' | 'take') => stepState?.busy !== undefined || stepState?.failure?.action === action;
  const operations: Recoverable[] = [
    {
      operation: saveRoomOperation,
      action: t('rooms.save'),
      told: told('save'),
      done: (sent: { name: string }) => t('rooms.saved', { room: sent.name }),
      read,
      settled: (
        sent: { name: string; capacity: number },
        outcome: 'done' | 'changed',
        answer: Parameters<RoomDraft['clearSent']>[2],
      ) => draft?.clearSent(sent, outcome, answer),
      failed:
        stepState &&
        ((answer, sent: { hotelId: string }) => {
          stepState.report('save', answer);
          void readAgain(sent.hotelId);
        }),
      lost: (sent: { hotelId: string }) => lost('rooms.failedSave', name, sent.hotelId),
    },
    {
      operation: takeRoomOperation,
      action: t('rooms.take'),
      told: told('take'),
      done: () => t('rooms.taken', { room: name }),
      read,
      failed:
        stepState &&
        ((answer, sent: { hotelId: string }) => {
          stepState.report('take', answer);
          void readAgain(sent.hotelId);
        }),
      lost: (sent: { hotelId: string }) => lost('rooms.takeFailed', name, sent.hotelId),
    },
  ];

  return useRecovery(operations);
}
