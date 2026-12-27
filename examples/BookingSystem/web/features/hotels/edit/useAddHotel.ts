import { useNavigate, useRouter } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { addHotel } from '../api';
import type { HotelChange } from './useHotelChange';
import type { NameDraft } from './useNameDraft';

/** "Add hotel". Every try of one panel has the same id, so a repetition does not add a second hotel. */
export function useAddHotel(draft: NameDraft, change: HotelChange) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const router = useRouter();
  const notify = useNotify();
  const [hotelId] = useState(() => crypto.randomUUID());

  /** To the panel of the new hotel, unless the user has gone somewhere else meanwhile. */
  const openNew = () => {
    if (router.latestLocation.pathname === '/hotels/new') {
      void navigate({ to: '/hotels/$hotelId', params: { hotelId }, search: true, replace: true, resetScroll: false });
    }
  };

  async function add() {
    const name = draft.checked();
    if (name === undefined) {
      return;
    }
    let answer = await change.send('add', () => addHotel({ hotelId, name }));
    if (answer === 'named' && (await change.hasName(hotelId, name))) {
      answer = 'done';
    }
    if (answer === undefined) {
      return;
    }
    if (answer === 'empty' || answer === 'long') {
      draft.refuse(answer);
      change.answered();
      return;
    }
    if (answer !== 'done') {
      change.answered({ action: 'add', kind: answer });
      return;
    }
    notify(t('hotels.added', { name }));
    // The panel of the new hotel is there only once the list has it.
    const read = await change.readAgain();
    change.answered(read ? undefined : { action: 'add', kind: 'unread' });
    if (read) {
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
