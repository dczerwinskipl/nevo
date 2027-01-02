import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { tellDone } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStep } from '../../../shared/step/useStep';
import type { Room } from '../read-model';
import { takeRoomOperation } from './operations';
import type { RoomChange } from './useRoomChange';

/** "Take out of use", after its question. Keeps the panel open if the list read after it fails. */
export function useDeactivateRoom(room: Room, change: RoomChange, onDeactivated?: () => void) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const operation = useOperation(takeRoomOperation);
  const step = useStep();
  const { roomId, hotelId, name, version } = room;

  /** Only while the panel in which the button was pressed was not left. */
  const closePanel = () => void navigate({ to: '/rooms', search: true, resetScroll: false });

  async function remove() {
    let answer = await change.send('take', room, () => operation.run({ version, hotelId, roomId }));
    if (answer === undefined) {
      return;
    }
    if (answer !== 'done') {
      // The new question is about the room as it is now. Unread, it is only an action that failed.
      if (answer === 'changed' && !(await change.readAgain(hotelId))) {
        answer = 'failed';
      }
      if (answer === 'inactive' || answer === 'gone') {
        void change.readAgain(hotelId);
      }
      change.answered({ action: 'take', kind: answer });
      return;
    }
    onDeactivated?.();
    change.show(hotelId, (rooms) => rooms.map((one) => (one.roomId === roomId ? { ...one, status: 'Inactive' } : one)));
    const { read, changed } = await tellDone({
      since: change.repeatedAs(),
      step,
      action: t('rooms.take'),
      message: () => notify(t('rooms.taken', { room: name })),
      read: () => change.readAgain(hotelId),
      present: (read) => (read && !change.left() ? change.version(hotelId, roomId) : undefined),
    });
    const left = change.left();
    change.answered(read ? undefined : { action: 'take', kind: 'unread' });
    // The panel stays where it says that the room was changed since.
    if (read && !left && !changed) {
      closePanel();
    }
  }

  return {
    remove,
    /** After "done, but not read": reads only, then closes the panel. */
    async readOnly() {
      if (await change.readOnly(hotelId)) {
        closePanel();
      }
    },
  };
}
