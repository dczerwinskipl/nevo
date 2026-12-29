import { useNavigate, useRouter } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { deactivateRoom } from '../api';
import type { Room } from '../read-model';
import type { RoomChange } from './useRoomChange';

/** "Take out of use", after its question. Keeps the panel open if the list read after it fails. */
export function useDeactivateRoom(room: Room, change: RoomChange, onDeactivated?: () => void) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const router = useRouter();
  const notify = useNotify();
  const { roomId, hotelId, name } = room;

  const closeIfStillHere = () => {
    if (router.latestLocation.pathname === `/rooms/${roomId}`) {
      void navigate({ to: '/rooms', search: true, resetScroll: false });
    }
  };

  async function remove() {
    const answer = await change.send('take', room, () => deactivateRoom(roomId));
    if (answer === undefined) {
      return;
    }
    if (answer !== 'done') {
      if (answer === 'inactive' || answer === 'changed' || answer === 'gone') {
        void change.readAgain(hotelId);
      }
      change.answered({ action: 'take', kind: answer });
      return;
    }
    onDeactivated?.();
    change.show(hotelId, (rooms) => rooms.map((one) => (one.roomId === roomId ? { ...one, status: 'Inactive' } : one)));
    notify(t('rooms.taken', { room: name }));
    const read = await change.readAgain(hotelId);
    const left = change.left();
    change.answered(read ? undefined : { action: 'take', kind: 'unread' });
    if (read && !left) {
      closeIfStillHere();
    }
  }

  return {
    remove,
    /** After "done, but not read": reads only, then closes the panel. */
    async readOnly() {
      if (await change.readOnly(hotelId)) {
        closeIfStillHere();
      }
    },
  };
}
