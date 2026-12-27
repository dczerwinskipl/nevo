import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { addHotel, deleteHotel, renameHotel } from '../api';
import { useHotels } from '../read-model';
import { useRoomCount } from '../useRoomCount';
import { HotelFailure } from './HotelFailure';
import { NameField } from './NameField';
import { isTaken } from './nameRules';
import { useHotelChange } from './useHotelChange';
import { useNameDraft } from './useNameDraft';

/** A hotel of the list: its name, and deleting it when it has one. */
export function HotelForm({ hotel }: { hotel: ManagedHotel }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const notify = useNotify();
  const label = useHotelLabel();
  const { managed, managesAll } = useHotel();
  const names = useHotels(true);
  const rooms = useRoomCount(hotel);
  const draft = useNameDraft(hotel.name ?? '');
  const change = useHotelChange();
  const [refusedForRooms, setRefusedForRooms] = useState(false);
  const { hotelId } = hotel;

  async function save() {
    const name = draft.checked();
    if (name === undefined || change.busy || name === hotel.name) {
      return;
    }
    const write = hotel.name ? renameHotel : addHotel;
    let refusal = await change.send('save', () => write({ hotelId, name }));
    if (refusal === 'named') {
      // Somebody has given it this very name: that is what was wanted.
      if ((await names.refetch()).data?.some((one) => one.hotelId === hotelId && one.name === name)) {
        refusal = undefined;
      }
    } else if (refusal === 'gone' || refusal === 'has-rooms') {
      void change.readAgain();
    }
    if (refusal) {
      change.answered({ action: 'save', kind: refusal });
      return;
    }
    change.show((hotels) => [...hotels.filter((one) => one.hotelId !== hotelId), { hotelId, name }]);
    draft.clear();
    change.answered();
    notify(t('hotels.saved', { name }));
    await change.read('save');
  }

  async function remove() {
    const former = label(hotelId, hotel.name);
    let refusal = await change.send('delete', () => deleteHotel(hotelId));
    // Deleted meanwhile is what was wanted.
    if (refusal === 'gone') {
      refusal = undefined;
    }
    if (refusal) {
      if (refusal === 'has-rooms') {
        setRefusedForRooms(true);
        void change.readAgain();
      }
      change.answered({ action: 'delete', kind: refusal });
      return;
    }
    if (managesAll) {
      // The panel closes before the hotel leaves the list.
      await navigate({ to: '/hotels', search: true, resetScroll: false });
    }
    change.show((hotels) => hotels.filter((one) => one.hotelId !== hotelId));
    draft.clear();
    change.answered();
    notify(t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', { name: former }));
    await change.read('delete');
  }

  const hasRooms = typeof rooms === 'number' && rooms > 0;
  const actions: BarAction[] = [
    {
      id: 'save',
      label: t('hotels.save'),
      busyLabel: t('hotels.saving'),
      disabled: hotel.name !== undefined && draft.name === hotel.name,
      onPress: () => void save(),
    },
    ...(hotel.name
      ? [
          {
            id: 'delete',
            label: t('hotels.delete'),
            busyLabel: t('hotels.deleting'),
            variant: 'secondary' as const,
            disabled: hasRooms || refusedForRooms,
            // After a refusal the message says it.
            reason: hasRooms && !refusedForRooms ? t('hotels.roomsForGood') : undefined,
            question: {
              text: t(managesAll ? 'hotels.disappears' : 'hotels.losesName'),
              confirm: t('hotels.delete'),
              keep: t('hotels.keep'),
            },
            onPress: () => void remove(),
          },
        ]
      : []),
  ];

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={actions}
          busy={change.busy}
          message={
            change.failure && {
              action: change.failure.action,
              content: <HotelFailure failure={change.failure} onRead={() => void change.readOnly()} />,
            }
          }
          state={hotel.name}
        />
      }
    >
      <NameField
        busy={change.busy !== undefined}
        draft={draft}
        note={t('hotels.seenBy')}
        onSubmit={() => void save()}
        taken={draft.name !== hotel.name && isTaken(draft.name, managed, hotelId)}
      />
    </PanelBody>
  );
}
