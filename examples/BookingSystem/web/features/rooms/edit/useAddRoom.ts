import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { doneAnswer, failureAnswer, isSignedOutError } from '../../../shared/api/answer';
import { operationId } from '../../../shared/api/operation';
import { useNotify } from '../../../shared/notify';
import { sayChangedSince } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { changeRoom } from '../api';
import { roomsKey, type Room } from '../read-model';
import { addRoomOperation } from './operations';
import { fieldOf, refusalOf } from './roomRefusal';
import type { RoomChange } from './useRoomChange';
import type { RoomDraft } from './useRoomDraft';

/** "Add room". Every try of one panel uses the same id, and `room.already-registered` reconciles with what was typed. */
export function useAddRoom(hotelId: string | undefined, draft: RoomDraft, change: RoomChange) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const notify = useNotify();
  const operation = useOperation(addRoomOperation);
  // The id of the new room is part of the draft, so that a try after a reload adds the same one.
  const { roomId } = draft;

  /** Only while the panel in which the button was pressed was not left. */
  const openAfterAdd = (targetHotelId: string) => {
    const inList = queries
      .getQueryData<readonly Room[]>(roomsKey(targetHotelId))
      ?.some((room) => room.roomId === roomId);
    if (inList) {
      void navigate({ to: '/rooms/$roomId', params: { roomId }, search: true, replace: true, resetScroll: false });
    } else {
      void navigate({ to: '/rooms', search: true, replace: true, resetScroll: false });
    }
  };

  async function add() {
    if (!hotelId) {
      return;
    }
    const values = draft.checked();
    if (!values) {
      return;
    }
    const targetHotelId = hotelId;
    const about = { hotelId: targetHotelId, name: values.name };
    let answer = await change.send('save', about, () =>
      operation.run({ roomId, hotelId: targetHotelId, ...values }),
    );
    if (answer === undefined) {
      return;
    }
    let alreadyRead = false;
    if (answer === 'registered') {
      const read = await change.readAgain(targetHotelId);
      const existing = read
        ? queries.getQueryData<readonly Room[]>(roomsKey(targetHotelId))?.find((room) => room.roomId === roomId)
        : undefined;
      if (!existing) {
        change.answered({ action: 'save', kind: 'failed' });
        return;
      }
      if (existing.name === values.name && existing.capacity === values.capacity) {
        answer = 'done';
        alreadyRead = true;
      } else {
        answer = await changeRoom({
          operationId: operationId(),
          version: existing.version,
          hotelId: existing.hotelId,
          roomId,
          ...values,
        }).then(
          (body) => refusalOf(doneAnswer(body)),
          // A 401 has no answer to read; this second request does not lead to the sign-in, as before.
          (error: unknown) => (isSignedOutError(error) ? ('failed' as const) : refusalOf(failureAnswer(error))),
        );
      }
    }
    if (answer !== 'done') {
      if (fieldOf(answer)) {
        change.answered({ action: 'save', kind: answer }, () => draft.refuse(answer as 'empty' | 'long' | 'invalid'));
      } else {
        change.answered({ action: 'save', kind: answer });
      }
      return;
    }
    // A repetition is told only once the room was read: it may have been changed since (N4).
    const since = change.repeatedAs();
    const added = t('rooms.added', { room: values.name });
    if (since === undefined) {
      notify(added);
    }
    const read = alreadyRead ? true : await change.readAgain(targetHotelId);
    const left = change.left();
    const present = read && !left ? change.version(targetHotelId, roomId) : undefined;
    // Said in the panel of the new room, which opens now.
    if (since !== undefined && !sayChangedSince(`room:${roomId}/room`, t('rooms.add'), since, present)) {
      notify(added);
    }
    change.answered(read ? undefined : { action: 'save', kind: 'unread' });
    if (read && !left) {
      openAfterAdd(targetHotelId);
    }
  }

  return {
    add,
    /** After "done, but not read": reads only, without registering again. */
    async readOnly() {
      if (hotelId && (await change.readOnly(hotelId))) {
        openAfterAdd(hotelId);
      }
    },
  };
}
