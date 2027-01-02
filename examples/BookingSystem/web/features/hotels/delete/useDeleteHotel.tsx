import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { Translated, useFailures } from '../../../shared/panel/failures';
import { tellDone } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStep } from '../../../shared/step/useStep';
import { roomsKey } from '../../rooms/read-model';
import { refusalOf } from '../hotelRefusal';
import type { HotelStep } from '../hotelStep';
import { deleteHotelOperation } from '../operations';
import { HOTELS_KEY, useAfterHotelChange, type Hotel } from '../read-model';

/**
 * "Delete hotel", after its question. With a right for all hotels the hotel leaves the list and its panel closes,
 * otherwise it loses its name and stays.
 */
export function useDeleteHotel(hotel: ManagedHotel, stepState: HotelStep, onDeleted: () => void) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const { tell } = useFailures();
  const queries = useQueryClient();
  const operation = useOperation(deleteHotelOperation);
  const { readAgain, hotelNamed, hotelVersion } = useAfterHotelChange();
  const step = useStep();
  const label = useHotelLabel();
  const { managesAll } = useHotel();
  const [refusedForRooms, setRefusedForRooms] = useState(false);
  const { hotelId } = hotel;

  async function remove() {
    if (operation.running) {
      return;
    }
    const former = label(hotelId, hotel.name);
    const pressed = stepState.press();
    stepState.start('delete');
    const settled = await operation.run({ version: hotel.version ?? '', hotelId });
    if (!settled) {
      stepState.finish();
      return;
    }
    let answer = refusalOf(settled.answer);
    const repeatedVersion = settled.repeated && settled.answer.kind === 'done' ? settled.answer.version : undefined;

    // Deleted meanwhile is what was wanted.
    if (answer === 'gone') {
      answer = 'done';
    }
    // The new question is about the hotel as it is now. Unread, it is only a deletion that failed.
    if (answer === 'changed') {
      if (!(await readAgain())) {
        answer = 'failed';
      } else if (hotelNamed(hotelId) === undefined) {
        // Somebody else deleted it, or took its name.
        answer = 'done';
      }
    }
    if (answer !== 'done') {
      if (answer === 'has-rooms') {
        setRefusedForRooms(true);
        void queries.invalidateQueries({ queryKey: roomsKey(hotelId) });
        void readAgain();
      }
      if (pressed.left()) {
        stepState.finish();
        tell({ title: <Translated id="hotels.deleteFailed" />, subject: former });
      } else {
        stepState.finish({ action: 'delete', kind: answer });
      }
      return;
    }
    // The panel closes before the hotel leaves the list, unless the user has gone somewhere else meanwhile.
    if (managesAll && !pressed.left()) {
      await navigate({ to: '/hotels', search: true, resetScroll: false });
    }
    queries.setQueryData<readonly Hotel[]>(HOTELS_KEY, (hotels) => hotels?.filter((one) => one.hotelId !== hotelId));
    onDeleted();
    stepState.finish();
    // A hotel that stays may have been named since a repeated deletion.
    await tellDone({
      since: repeatedVersion,
      step,
      action: t('hotels.delete'),
      message: () => notify(t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', { name: former })),
      read: async () => {
        const read = await readAgain();
        if (!read && !pressed.left()) {
          stepState.setFailure({ action: 'delete', kind: 'unread' });
        }

        return read;
      },
      present: (read) => (read && !pressed.left() ? hotelVersion(hotelId) : undefined),
    });
  }

  return { remove, refusedForRooms };
}
