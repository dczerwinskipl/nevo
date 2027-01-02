import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { sayChangedSince } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStep } from '../../../shared/step/useStep';
import type { Room } from '../read-model';
import { saveRoomOperation } from './operations';
import { fieldOf } from './roomRefusal';
import type { RoomChange } from './useRoomChange';
import type { RoomDraft } from './useRoomDraft';

/** "Save changes" of an active room: always sends both name and capacity. */
export function useSaveRoom(room: Room, draft: RoomDraft, change: RoomChange) {
  const { t } = useTranslation();
  const notify = useNotify();
  const operation = useOperation(saveRoomOperation);
  const step = useStep();

  return async () => {
    const values = draft.checked();
    if (!values || (values.name === room.name && values.capacity === room.capacity)) {
      return;
    }
    const { roomId, hotelId, version } = room;
    let answer = await change.send('save', room, () => operation.run({ version, hotelId, roomId, ...values }));
    if (answer === undefined) {
      return;
    }
    if (answer !== 'done') {
      if (fieldOf(answer)) {
        change.answered({ action: 'save', kind: answer }, () => draft.refuse(answer as 'empty' | 'long' | 'invalid'));
        return;
      }
      // What the user compares with is the room as it is now. Unread, it is only a save that failed.
      if (answer === 'changed' && !(await change.readAgain(hotelId))) {
        answer = 'failed';
      }
      if (answer === 'inactive' || answer === 'gone') {
        void change.readAgain(hotelId);
      }
      change.answered({ action: 'save', kind: answer });
      return;
    }
    change.show(hotelId, (rooms) =>
      rooms.map((one) => (one.roomId === roomId ? { ...one, ...values } : one)),
    );
    draft.clear();
    change.answered();
    // A repetition is told only once the room was read: it may have been changed since (N4).
    const since = change.repeatedAs();
    const saved = t('rooms.saved', { room: values.name });
    if (since === undefined) {
      notify(saved);
    }
    const read = await change.read(hotelId, 'save');
    const present = read && !change.left() ? change.version(hotelId, roomId) : undefined;
    if (since !== undefined && !sayChangedSince(step, t('rooms.save'), since, present)) {
      notify(saved);
    }
  };
}
