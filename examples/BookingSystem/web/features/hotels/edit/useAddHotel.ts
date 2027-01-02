import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { sayChangedSince } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { addHotelOperation } from './operations';
import type { HotelChange } from './useHotelChange';
import type { NameDraft } from './useNameDraft';

/** "Add hotel". Every try of one panel has the same id, so a repetition does not add a second hotel. */
export function useAddHotel(draft: NameDraft, change: HotelChange) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const operation = useOperation(addHotelOperation);
  // The id of the new hotel is part of the draft, so that a try after a reload adds the same one.
  const { hotelId } = draft;
  /** To the panel of the new hotel. Only while the panel in which the button was pressed was not left. */
  const openNew = (draftName?: string) =>
    void navigate({
      to: '/hotels/$hotelId',
      params: { hotelId },
      search: true,
      replace: true,
      resetScroll: false,
      state: draftName ? { draftName } : undefined,
    });

  async function add() {
    const name = draft.checked();
    if (name === undefined) {
      return;
    }
    let answer = await change.send('add', name, () => operation.run({ hotelId, name }));
    if (answer === 'named' && (await change.readAgain())) {
      const existing = change.hotelNamed(hotelId);
      if (existing === name) {
        answer = 'done';
      } else if (existing !== undefined) {
        // Added by an earlier press whose answer was lost; open its panel so "Save name" can rename it.
        // Not added with this name: said when the panel was left, otherwise the panel of the hotel is opened.
        const left = change.left();
        change.answered(left ? { action: 'add', kind: 'named' } : undefined);
        if (!left) {
          openNew(name);
        }
        return;
      }
    }
    if (answer === undefined) {
      return;
    }
    if (answer === 'empty' || answer === 'long') {
      change.answered({ action: 'add', kind: answer }, () => draft.refuse(answer));
      return;
    }
    if (answer !== 'done') {
      change.answered({ action: 'add', kind: answer });
      return;
    }
    // A repetition is told only once the name was read: it may have been changed since (N4).
    const since = change.repeatedAs();
    const added = t('hotels.added', { name });
    if (since === undefined) {
      notify(added);
    }
    // The panel of the new hotel is there only once the list has it.
    const read = await change.readAgain();
    const left = change.left();
    const present = read && !left ? change.hotelVersion(hotelId) : undefined;
    if (since !== undefined && !sayChangedSince(`hotel:${hotelId}/hotel`, t('hotels.add'), since, present)) {
      notify(added);
    }
    change.answered(read ? undefined : { action: 'add', kind: 'unread' });
    if (read && !left) {
      openNew();
    }
  }

  return {
    hotelId,
    add,
    /** After "done, but not read": reads only. */
    async readOnly() {
      if (await change.readOnly()) {
        openNew();
      }
    },
  };
}
