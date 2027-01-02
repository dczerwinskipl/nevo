import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { Translated, useFailures } from '../../../shared/panel/failures';
import { tellDone } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStepStore } from '../../../shared/step/useStep';
import { refusalOf } from '../hotelRefusal';
import type { HotelStep } from '../hotelStep';
import { addHotelOperation } from '../operations';
import { useAfterHotelChange } from '../read-model';
import type { NameDraft } from '../useNameDraft';

/** "Add hotel". Every try of one panel has the same id, so a repetition does not add a second hotel. */
export function useAddHotel(draft: NameDraft, stepState: HotelStep) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const { tell } = useFailures();
  const store = useStepStore();
  const operation = useOperation(addHotelOperation);
  const { readAgain, hotelNamed, hotelVersion } = useAfterHotelChange();
  // The id of the new hotel is part of the draft, so that a try after a reload adds the same one.
  const { hotelId } = draft;

  /** To the panel of the new hotel. Only while the panel in which the button was pressed was not left. */
  const openNew = () =>
    void navigate({
      to: '/hotels/$hotelId',
      params: { hotelId },
      search: true,
      replace: true,
      resetScroll: false,
    });

  async function add() {
    const name = draft.checked();
    if (name === undefined || operation.running) {
      return;
    }
    const pressed = stepState.press();
    stepState.start('add');
    const settled = await operation.run({ hotelId, name });
    if (!settled) {
      stepState.finish();
      return;
    }
    let answer = refusalOf(settled.answer);
    const repeatedVersion = settled.repeated && settled.answer.kind === 'done' ? settled.answer.version : undefined;

    if (answer === 'named' && (await readAgain())) {
      const existing = hotelNamed(hotelId);
      if (existing === name) {
        answer = 'done';
      } else if (existing !== undefined) {
        // Added by an earlier press whose answer was lost; open its panel with the typed name as draft (S6).
        const left = pressed.left();
        stepState.finish();
        if (left) {
          tell({ title: <Translated id="hotels.saveFailed" />, subject: name });
        } else {
          const nextStep = `hotel:${hotelId}/hotel`;
          store.setNote(nextStep, 'added');
          store.setDraft(nextStep, { name, hotelId, version: hotelVersion(hotelId) });
          openNew();
        }
        return;
      }
    }

    if (answer === 'empty' || answer === 'long') {
      const left = pressed.left();
      if (left) {
        stepState.finish();
        tell({ title: <Translated id="hotels.saveFailed" />, subject: name });
      } else if (draft.fieldRef.current) {
        stepState.finish();
        draft.refuse(answer);
      } else {
        // Panel rebuilt on resize: show above the button.
        stepState.finish({ action: 'add', kind: answer });
      }
      return;
    }

    if (answer !== 'done') {
      if (pressed.left()) {
        stepState.finish();
        tell({ title: <Translated id="hotels.saveFailed" />, subject: name });
      } else {
        stepState.finish({ action: 'add', kind: answer });
      }
      return;
    }

    const { read } = await tellDone({
      since: repeatedVersion,
      step: `hotel:${hotelId}/hotel`,
      action: t('hotels.add'),
      message: () => notify(t('hotels.added', { name })),
      // The panel of the new hotel is there only once the list has it.
      read: readAgain,
      present: (ok) => (ok && !pressed.left() ? hotelVersion(hotelId) : undefined),
    });
    const left = pressed.left();
    stepState.finish(read || left ? undefined : { action: 'add', kind: 'unread' });
    if (read && !left) {
      openNew();
    }
  }

  return {
    hotelId,
    add,
    /** After "done, but not read": reads only. */
    async readOnly() {
      const pressed = stepState.press();
      const read = await readAgain();
      if (pressed.overtaken() || pressed.left()) {
        return;
      }
      if (read) {
        stepState.setFailure(undefined);
        openNew();
      }
    },
  };
}
