import { useNavigate, useRouter } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { deactivateRoom } from '../api';
import type { Room } from '../read-model';
import type { RoomChange } from './useRoomChange';

/** "Take out of use", after its question. Permanently deactivates the room and closes its panel. */
export function useDeactivateRoom(room: Room | undefined, change: RoomChange) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const router = useRouter();
  const notify = useNotify();

  return async () => {
    if (!room) {
      return;
    }
    const { roomId, hotelId, name } = room;
    const answer = await change.send('take', () => deactivateRoom(roomId));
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
    // Close the panel before marking the room inactive in cache, unless the user navigated away meanwhile.
    if (router.latestLocation.pathname === `/rooms/${roomId}`) {
      await navigate({ to: '/rooms', search: true, resetScroll: false });
    }
    change.show(hotelId, (rooms) =>
      rooms.map((one) => (one.roomId === roomId ? { ...one, status: 'Inactive' } : one)),
    );
    change.answered();
    notify(t('rooms.taken', { room: name }));
    await change.read(hotelId, 'take');
  };
}
