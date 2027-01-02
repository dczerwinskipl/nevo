import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useFailureHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { Translated, useFailures } from '../../../shared/panel/failures';
import { tellDone } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStepStore } from '../../../shared/step/useStep';
import { reservationsKey } from '../../reservations/read-model';
import { addRoomOperation } from '../operations';
import { useAfterRoomChange } from '../read-model';
import { fieldOf, refusalOf } from '../roomRefusal';
import type { RoomStep } from '../roomStep';
import type { RoomDraft } from '../useRoomDraft';

/**
 * "Add room". Every try of one panel uses the same id. On `room.already-registered` with differing values, opens the
 * existing room with the typed values as a draft without writing (S6, V6, E2).
 */
export function useAddRoom(hotelId: string | undefined, draft: RoomDraft, stepState: RoomStep) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const notify = useNotify();
  const { tell } = useFailures();
  const failureHotel = useFailureHotel();
  const store = useStepStore();
  const operation = useOperation(addRoomOperation);
  const { readAgain, roomOf, version: cachedVersion } = useAfterRoomChange();
  // The id of the new room is part of the draft, so that a try after a reload adds the same one.
  const { roomId } = draft;

  const refresh = (targetHotelId: string) => {
    void queries.invalidateQueries({ queryKey: reservationsKey(targetHotelId) });

    return readAgain(targetHotelId);
  };

  /** Only while the panel in which the button was pressed was not left. */
  const openAfterAdd = (targetHotelId: string) => {
    if (roomOf(targetHotelId, roomId)) {
      void navigate({ to: '/rooms/$roomId', params: { roomId }, search: true, replace: true, resetScroll: false });
    } else {
      void navigate({ to: '/rooms', search: true, replace: true, resetScroll: false });
    }
  };

  async function add() {
    if (!hotelId || operation.running) {
      return;
    }
    const values = draft.checked();
    if (!values) {
      return;
    }
    const targetHotelId = hotelId;
    const about = { subject: values.name, hotel: failureHotel(targetHotelId) };
    const pressed = stepState.press();
    stepState.start('save');
    const settled = await operation.run({ roomId, hotelId: targetHotelId, ...values });
    if (!settled) {
      stepState.finish();
      return;
    }
    let answer = refusalOf(settled.answer);
    const repeatedVersion = settled.repeated && settled.answer.kind === 'done' ? settled.answer.version : undefined;

    let alreadyRead = false;
    if (answer === 'registered') {
      const read = await refresh(targetHotelId);
      const existing = read ? roomOf(targetHotelId, roomId) : undefined;
      if (!existing) {
        if (pressed.left()) {
          stepState.finish();
          tell({ ...about, title: <Translated id="rooms.failedSave" /> });
        } else {
          stepState.finish({ action: 'save', kind: 'failed' });
        }
        return;
      }
      if (existing.name === values.name && existing.capacity === values.capacity) {
        answer = 'done';
        alreadyRead = true;
      } else {
        // Added by an earlier press whose answer was lost; open its panel with the typed values as draft (S6).
        // Nothing is written until the user explicitly presses "Save changes".
        const left = pressed.left();
        stepState.finish();
        if (left) {
          tell({ ...about, title: <Translated id="rooms.failedSave" /> });
        } else {
          const nextStep = `room:${roomId}/room`;
          store.setNote(nextStep, 'added');
          store.setDraft(nextStep, {
            name: values.name,
            capacity: values.capacity,
            version: existing.version,
            hotelId: targetHotelId,
          });
          void navigate({ to: '/rooms/$roomId', params: { roomId }, search: true, replace: true, resetScroll: false });
        }
        return;
      }
    }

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
      } else if (pressed.left()) {
        stepState.finish();
        tell({ ...about, title: <Translated id="rooms.failedSave" /> });
      } else {
        stepState.finish({ action: 'save', kind: answer });
      }
      return;
    }

    const { read } = await tellDone({
      since: repeatedVersion,
      // Said in the panel of the new room, which opens now.
      step: `room:${roomId}/room`,
      action: t('rooms.add'),
      message: () => notify(t('rooms.added', { room: values.name })),
      read: async () => alreadyRead || (await refresh(targetHotelId)),
      present: (ok) => (ok && !pressed.left() ? cachedVersion(targetHotelId, roomId) : undefined),
    });
    const left = pressed.left();
    stepState.finish(read || left ? undefined : { action: 'save', kind: 'unread' });
    if (read && !left) {
      openAfterAdd(targetHotelId);
    }
  }

  return {
    add,
    /** After "done, but not read": reads only, without registering again. */
    async readOnly() {
      if (!hotelId) {
        return;
      }
      const pressed = stepState.press();
      const read = await refresh(hotelId);
      if (pressed.overtaken() || pressed.left()) {
        return;
      }
      if (read) {
        stepState.setFailure(undefined);
        openAfterAdd(hotelId);
      }
    },
  };
}
