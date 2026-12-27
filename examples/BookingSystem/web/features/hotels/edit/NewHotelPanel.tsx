import { useNavigate, useRouter } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { addHotel } from '../api';
import { useHotels } from '../read-model';
import { HotelFailure } from './HotelFailure';
import { NameField } from './NameField';
import { isTaken } from './nameRules';
import { useHotelChange } from './useHotelChange';
import { useNameDraft } from './useNameDraft';

export function NewHotelPanel() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const router = useRouter();
  const notify = useNotify();
  const { managed } = useHotel();
  const names = useHotels(true);
  const draft = useNameDraft('');
  const change = useHotelChange();
  // The same for every try of this panel, so a repetition does not add a second hotel.
  const [hotelId] = useState(() => crypto.randomUUID());

  async function add() {
    const name = draft.checked();
    if (name === undefined || change.busy) {
      return;
    }
    let refusal = await change.send('add', () => addHotel({ hotelId, name }));
    if (refusal === 'named' && (await names.refetch()).data?.some((one) => one.hotelId === hotelId && one.name === name)) {
      refusal = undefined;
    }
    if (refusal) {
      change.answered({ action: 'add', kind: refusal });
      return;
    }
    notify(t('hotels.added', { name }));
    // The panel of the new hotel is there only once the list has it.
    const read = await change.readAgain();
    change.answered(read ? undefined : { action: 'add', kind: 'unread' });
    // Not when the user has gone somewhere else meanwhile.
    if (read && router.latestLocation.pathname === '/hotels/new') {
      void navigate({ to: '/hotels/$hotelId', params: { hotelId }, search: true, replace: true, resetScroll: false });
    }
  }

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[{ id: 'add', label: t('hotels.add'), busyLabel: t('hotels.saving'), onPress: () => void add() }]}
          busy={change.busy}
          message={
            change.failure && {
              action: change.failure.action,
              content: <HotelFailure failure={change.failure} onRead={() => void change.readOnly()} />,
            }
          }
        />
      }
    >
      <NameField
        busy={change.busy !== undefined}
        draft={draft}
        note={t('hotels.givesNoRights')}
        onSubmit={() => void add()}
        taken={isTaken(draft.name, managed, hotelId)}
      />
    </PanelBody>
  );
}
