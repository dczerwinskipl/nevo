import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { useFailureHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { Translated, useFailures } from '../../../shared/panel/failures';
import { tellDone } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStep } from '../../../shared/step/useStep';
import { reservationsKey } from '../../reservations/read-model';
import { saveRoomOperation } from '../operations';
import { roomsKey, useAfterRoomChange, type Room } from '../read-model';
import { fieldOf, refusalOf } from '../roomRefusal';
import type { RoomStep } from '../roomStep';
import type { RoomDraft } from '../useRoomDraft';

/** "Save changes" of an active room: always sends both name and capacity with hotelId and version. */
export function useSaveRoom(room: Room, draft: RoomDraft, stepState: RoomStep, onSaved: () => void) {
  const { t } = useTranslation();
  const notify = useNotify();
  const { tell } = useFailures();
  const failureHotel = useFailureHotel();
  const queries = useQueryClient();
  const operation = useOperation(saveRoomOperation);
  const { readAgain, version: cachedVersion } = useAfterRoomChange();
  const step = useStep();

  const refresh = (hotelId: string) => {
    void queries.invalidateQueries({ queryKey: reservationsKey(hotelId) });

    return readAgain(hotelId);
  };

  return async () => {
    const values = draft.checked();
    if (!values || (values.name === room.name && values.capacity === room.capacity) || operation.running) {
      return;
    }
    const { roomId, hotelId, version, name: formerName } = room;
    const about = { subject: formerName, hotel: failureHotel(hotelId) };
    const pressed = stepState.press();
    stepState.start('save');
    const settled = await operation.run({ version, hotelId, roomId, ...values });
    if (!settled) {
      stepState.finish();
      return;
    }
    let answer = refusalOf(settled.answer);
    const repeatedVersion = settled.repeated && settled.answer.kind === 'done' ? settled.answer.version : undefined;

    if (answer !== 'done') {
      if (fieldOf(answer)) {
        if (pressed.left()) {
          stepState.finish();
          tell({ ...about, title: <Translated id="rooms.failedSave" /> });
        } else if (draft.nameRef.current) {
          stepState.finish();
          draft.refuse(answer as 'empty' | 'long' | 'invalid');
        } else {
          stepState.finish({ action: 'save', kind: answer });
        }
        return;
      }
      // What the user compares with is the room as it is now. Unread, it is only a save that failed.
      if (answer === 'changed' && !(await refresh(hotelId))) {
        answer = 'failed';
      }
      if (answer === 'inactive' || answer === 'gone') {
        void refresh(hotelId);
      }
      if (pressed.left()) {
        stepState.finish();
        tell({ ...about, title: <Translated id="rooms.failedSave" /> });
      } else {
        stepState.finish({ action: 'save', kind: answer });
      }
      return;
    }

    const nextVersion = settled.answer.kind === 'done' && settled.answer.version ? settled.answer.version : version;
    queries.setQueryData<readonly Room[]>(roomsKey(hotelId), (rooms) =>
      rooms?.map((one) => (one.roomId === roomId ? { ...one, ...values, version: nextVersion } : one)),
    );
    draft.clear();
    onSaved();
    stepState.finish();
    await tellDone({
      since: repeatedVersion,
      step,
      action: t('rooms.save'),
      message: () => notify(t('rooms.saved', { room: values.name })),
      read: async () => {
        const read = await refresh(hotelId);
        if (!read && !pressed.left()) {
          stepState.setFailure({ action: 'save', kind: 'unread' });
        }

        return read;
      },
      present: (read) => (read && !pressed.left() ? cachedVersion(hotelId, roomId) : undefined),
    });
  };
}
