import { useTranslation } from 'react-i18next';

import { operationId } from '../../../shared/api/operation';
import { useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { addHotel, renameHotel } from '../api';
import type { HotelChange } from './useHotelChange';
import type { NameDraft } from './useNameDraft';

/** "Save name" of a hotel of the list. One without a name is added to the list of hotels, with the id it has. */
export function useSaveName(hotel: ManagedHotel, draft: NameDraft, change: HotelChange, onSaved: () => void) {
  const { t } = useTranslation();
  const notify = useNotify();
  const { hotelId } = hotel;
  const label = useHotelLabel();

  return async () => {
    const name = draft.checked();
    if (name === undefined || name === hotel.name) {
      return;
    }
    const write = () =>
      hotel.name
        ? renameHotel({ operationId: operationId(), version: hotel.version ?? '', hotelId, name })
        : addHotel({ operationId: operationId(), hotelId, name });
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
    notify(t('hotels.saved', { name }));
    await change.read('save');
  };
}
