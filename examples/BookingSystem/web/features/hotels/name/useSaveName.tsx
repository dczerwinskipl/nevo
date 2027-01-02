import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';

import { useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { Translated, useFailures } from '../../../shared/panel/failures';
import { tellDone } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { refusalOf } from '../hotelRefusal';
import type { HotelStep } from '../hotelStep';
import { addHotelOperation, renameHotelOperation } from '../operations';
import { HOTELS_KEY, useAfterHotelChange, type Hotel } from '../read-model';
import type { NameDraft } from '../useNameDraft';

/** "Save name" of a hotel of the list. One without a name is added to the list of hotels, with the id it has. */
export function useSaveName(hotel: ManagedHotel, draft: NameDraft, stepState: HotelStep, onSaved: () => void) {
  const { t } = useTranslation();
  const notify = useNotify();
  const { tell } = useFailures();
  const queries = useQueryClient();
  const store = useStepStore();
  const { hotelId } = hotel;
  const label = useHotelLabel();
  const step = useStep();
  const rename = useOperation(renameHotelOperation);
  const add = useOperation(addHotelOperation);
  const { readAgain, hotelNamed, hotelVersion } = useAfterHotelChange();

  return async () => {
    const name = draft.checked();
    if (name === undefined || name === hotel.name || rename.running) {
      return;
    }
    const subject = label(hotelId, hotel.name);
    const pressed = stepState.press();
    stepState.clearFailure();
    const settled = await (hotel.name
      ? rename.run({ version: hotel.version ?? '', hotelId, name }, 'save')
      : add.run({ hotelId, name }, 'save'));
    if (!settled) {
      return;
    }
    let answer = refusalOf(settled.answer);
    const repeatedVersion = settled.repeated && settled.answer.kind === 'done' ? settled.answer.version : undefined;

    // Somebody has given it this very name: that is what was wanted.
    if (answer === 'named' && (await readAgain()) && hotelNamed(hotelId) === name) {
      answer = 'done';
    }

    if (answer === 'empty' || answer === 'long') {
      if (pressed.left()) {
        tell({ title: <Translated id="hotels.saveFailed" />, subject });
      } else if (draft.fieldRef.current) {
        stepState.finish();
        draft.refuse(answer);
      } else {
        stepState.finish({ action: 'save', kind: answer });
      }
      return;
    }

    if (answer !== 'done') {
      if (answer === 'gone') {
        void readAgain();
      }
      // What the user compares with is the name as it is now. Unread, it is only a save that failed.
      if (answer === 'changed') {
        if (!(await readAgain())) {
          answer = 'failed';
        } else if (hotel.name && hotelNamed(hotelId) === undefined) {
          // Deleted meanwhile: saving again would add it, and a change never creates.
          answer = 'gone';
        }
      }
      if (pressed.left()) {
        tell({ title: <Translated id="hotels.saveFailed" />, subject });
      } else {
        stepState.finish({ action: 'save', kind: answer });
      }
      return;
    }

    const nextVersion = settled.answer.kind === 'done' && settled.answer.version ? settled.answer.version : (hotel.version ?? '');
    queries.setQueryData<readonly Hotel[]>(HOTELS_KEY, (hotels) =>
      hotels ? [...hotels.filter((one) => one.hotelId !== hotelId), { hotelId, name, version: nextVersion }] : hotels,
    );
    if (!pressed.left()) {
      // Clear directly in the step store so a rebuilt form after resize sees it immediately (F1).
      store.setDraft(step, undefined);
      onSaved();
      stepState.finish();
    }
    await tellDone({
      since: repeatedVersion,
      step,
      action: t('hotels.save'),
      message: () => notify(t('hotels.saved', { name })),
      read: async () => {
        const read = await readAgain();
        if (!read && !pressed.left()) {
          stepState.setFailure({ action: 'save', kind: 'unread' });
        }

        return read;
      },
      present: (read) => (read && !pressed.left() ? hotelVersion(hotelId) : undefined),
    });
  };
}
