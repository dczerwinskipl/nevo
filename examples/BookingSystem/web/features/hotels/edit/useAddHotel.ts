import { useNavigate, useRouter } from '@tanstack/react-router';
import { useEffect, useRef, useState } from 'react';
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
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  /** To the panel of the new hotel, unless this panel was left meanwhile. */
  const openNew = (draftName?: string) => {
    if (mounted.current && router.latestLocation.pathname === '/hotels/new') {
      void navigate({
        to: '/hotels/$hotelId',
        params: { hotelId },
        search: true,
        replace: true,
        resetScroll: false,
        state: draftName ? ({ draftName } as never) : undefined,
      });
    }
  };

  async function add() {
    const name = draft.checked();
    if (name === undefined) {
      return;
    }
    let answer = await change.send('add', () => addHotel({ hotelId, name }));
    if (answer === 'named' && (await change.readAgain())) {
      const existing = change.hotelNamed(hotelId);
      if (existing === name) {
        answer = 'done';
      } else if (existing !== undefined) {
        // Added by an earlier press whose answer was lost; open its panel so "Save name" can rename it.
        change.answered();
        openNew(name);
        return;
      }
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
