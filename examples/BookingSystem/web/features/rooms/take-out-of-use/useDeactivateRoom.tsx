import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useFailureHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { Translated, useFailures } from '../../../shared/panel/failures';
import { tellDone } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStep } from '../../../shared/step/useStep';
import { reservationsKey } from '../../reservations/read-model';
import { takeRoomOperation } from '../operations';
import { roomsKey, useAfterRoomChange, type Room } from '../read-model';
import { refusalOf } from '../roomRefusal';
import type { RoomStep } from '../roomStep';

/** "Take out of use", after its question. Keeps the panel open if the list read after it fails. */
export function useDeactivateRoom(room: Room, stepState: RoomStep, onDeactivated?: () => void) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const { tell } = useFailures();
  const failureHotel = useFailureHotel();
  const queries = useQueryClient();
  const operation = useOperation(takeRoomOperation);
  const { readAgain, version: cachedVersion } = useAfterRoomChange();
  const step = useStep();
  const { roomId, hotelId, name, version } = room;

  const refresh = (targetHotelId: string) => {
    void queries.invalidateQueries({ queryKey: reservationsKey(targetHotelId) });

    return readAgain(targetHotelId);
  };

  /** Only while the panel in which the button was pressed was not left. */
  const closePanel = () => void navigate({ to: '/rooms', search: true, resetScroll: false });

  async function remove() {
    if (operation.running) {
      return;
    }
    const about = { subject: name, hotel: failureHotel(hotelId) };
    const pressed = stepState.press();
    stepState.start('take');
    const settled = await operation.run({ version, hotelId, roomId });
    if (!settled) {
      stepState.finish();
      return;
    }
    let answer = refusalOf(settled.answer);
    const repeatedVersion = settled.repeated && settled.answer.kind === 'done' ? settled.answer.version : undefined;

    if (answer !== 'done') {
      // The new question is about the room as it is now. Unread, it is only an action that failed.
      if (answer === 'changed' && !(await refresh(hotelId))) {
        answer = 'failed';
      }
      if (answer === 'inactive' || answer === 'gone') {
        void refresh(hotelId);
      }
      if (pressed.left()) {
        stepState.finish();
        tell({ ...about, title: <Translated id="rooms.takeFailed" /> });
      } else {
        stepState.finish({ action: 'take', kind: answer });
      }
      return;
    }

    onDeactivated?.();
    const nextVersion = settled.answer.kind === 'done' && settled.answer.version ? settled.answer.version : version;
    queries.setQueryData<readonly Room[]>(roomsKey(hotelId), (rooms) =>
      rooms?.map((one) => (one.roomId === roomId ? { ...one, status: 'Inactive', version: nextVersion } : one)),
    );
    const { read, changed } = await tellDone({
      since: repeatedVersion,
      step,
      action: t('rooms.take'),
      message: () => notify(t('rooms.taken', { room: name })),
      read: () => refresh(hotelId),
      present: (ok) => (ok && !pressed.left() ? cachedVersion(hotelId, roomId) : undefined),
    });
    const left = pressed.left();
    stepState.finish(read || left ? undefined : { action: 'take', kind: 'unread' });
    // The panel stays where it says that the room was changed since.
    if (read && !left && !changed) {
      closePanel();
    }
  }

  return {
    remove,
    /** After "done, but not read": reads only, then closes the panel. */
    async readOnly() {
      const pressed = stepState.press();
      const read = await refresh(hotelId);
      if (pressed.overtaken() || pressed.left()) {
        return;
      }
      if (read) {
        stepState.setFailure(undefined);
        closePanel();
      }
    },
  };
}
