import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { changeRoom } from '../api';
import type { Room } from '../read-model';
import { fieldOf } from './roomRefusal';
import type { RoomChange } from './useRoomChange';
import type { RoomDraft } from './useRoomDraft';

/** "Save changes" of an active room: always sends both name and capacity. */
export function useSaveRoom(room: Room | undefined, draft: RoomDraft, change: RoomChange) {
  const { t } = useTranslation();
  const notify = useNotify();

  return async () => {
    if (!room) {
      return;
    }
    const values = draft.checked();
    if (!values || (values.name === room.name && values.capacity === room.capacity)) {
      return;
    }
    const { roomId, hotelId } = room;
    const answer = await change.send('save', () => changeRoom({ roomId, ...values }));
    if (answer === undefined) {
      return;
    }
    if (answer !== 'done') {
      if (fieldOf(answer)) {
        draft.refuse(answer as 'empty' | 'long' | 'invalid');
        change.answered();
        return;
      }
      if (answer === 'inactive' || answer === 'changed' || answer === 'gone') {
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
    notify(t('rooms.saved', { room: values.name }));
    await change.read(hotelId, 'save');
  };
}
