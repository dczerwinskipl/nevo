import { useTranslation } from 'react-i18next';

import { useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { sayChangedSince } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStep } from '../../../shared/step/useStep';
import { addHotelOperation, renameHotelOperation } from './operations';
import type { HotelChange } from './useHotelChange';
import type { NameDraft } from './useNameDraft';

/** "Save name" of a hotel of the list. One without a name is added to the list of hotels, with the id it has. */
export function useSaveName(hotel: ManagedHotel, draft: NameDraft, change: HotelChange, onSaved: () => void) {
  const { t } = useTranslation();
  const notify = useNotify();
  const { hotelId } = hotel;
  const label = useHotelLabel();
  const step = useStep();
  const rename = useOperation(renameHotelOperation);
  const add = useOperation(addHotelOperation);

  return async () => {
    const name = draft.checked();
    if (name === undefined || name === hotel.name) {
      return;
    }
    const write = () =>
      hotel.name ? rename.run({ version: hotel.version ?? '', hotelId, name }) : add.run({ hotelId, name });
    let answer = await change.send('save', label(hotelId, hotel.name), write);
    // Somebody has given it this very name: that is what was wanted.
    if (answer === 'named' && (await change.hasName(hotelId, name))) {
      answer = 'done';
    }
    if (answer === undefined) {
      return;
    }
    if (answer === 'empty' || answer === 'long') {
      const wrong = answer;
      change.answered({ action: 'save', kind: wrong }, () => draft.refuse(wrong));
      return;
    }
    if (answer !== 'done') {
      if (answer === 'gone') {
        void change.readAgain();
      }
      // What the user compares with is the name as it is now. Unread, it is only a save that failed.
      if (answer === 'changed') {
        if (!(await change.readAgain())) {
          answer = 'failed';
        } else if (hotel.name && change.hotelNamed(hotelId) === undefined) {
          // Deleted meanwhile: saving again would add it, and a change never creates.
          answer = 'gone';
        }
      }
      change.answered({ action: 'save', kind: answer });
      return;
    }
    change.show((hotels) => [
      ...hotels.filter((one) => one.hotelId !== hotelId),
      { hotelId, name, version: hotel.version ?? '' },
    ]);
    draft.clear();
    onSaved();
    change.answered();
    // A repetition is told only once the name was read: it may have been changed since (N4).
    const since = change.repeatedAs();
    const saved = t('hotels.saved', { name });
    if (since === undefined) {
      notify(saved);
    }
    const read = await change.read('save');
    const present = read && !change.left() ? change.hotelVersion(hotelId) : undefined;
    if (since !== undefined && !sayChangedSince(step, t('hotels.save'), since, present)) {
      notify(saved);
    }
  };
}
