import { useNavigate, useRouterState } from '@tanstack/react-router';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, type ManagedHotel } from '../../../shared/hotel';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { HotelReviewNotice } from '../name/HotelReviewNotice';
import { useRoomCount } from '../useRoomCount';
import { HotelFailure } from './HotelFailure';
import { NameField } from './NameField';
import { isTaken } from './nameRules';
import { useDeleteHotel } from './useDeleteHotel';
import { useHotelChange } from './useHotelChange';
import type { NameDraft } from './useNameDraft';
import { useSaveName } from './useSaveName';

/** A hotel of the list: its name, and deleting it when it has one. */
export function HotelForm({
  hotel,
  draft,
  listed,
}: {
  hotel: ManagedHotel;
  draft: NameDraft;
  /** False for a hotel that left the list while something was typed for it. */
  listed: boolean;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { managed, managesAll } = useHotel();
  const initialDraft = useRouterState({ select: ({ location }) => location.state.draftName });
  // The panel was opened by "Add hotel" for a hotel that exists.
  const [added, setAdded] = useState(initialDraft !== undefined);
  useEffect(() => {
    if (initialDraft !== undefined) {
      void navigate({
        to: '/hotels/$hotelId',
        params: { hotelId: hotel.hotelId },
        search: true,
        replace: true,
        resetScroll: false,
        state: {},
      });
    }
  }, [hotel.hotelId, initialDraft, navigate]);
  const rooms = useRoomCount(hotel);
  const change = useHotelChange();
  const save = useSaveName(hotel, draft, change);
  const { remove, refusedForRooms } = useDeleteHotel(hotel, change, draft.clear);

  const gone = !listed || change.failure?.kind === 'gone';
  const differs = draft.name !== (hotel.name ?? '');
  // Somebody else changed or named the hotel, and it was read since.
  const changed =
    !gone && (change.failure?.kind === 'changed' || (change.failure?.kind === 'named' && hotel.name !== undefined))
      ? change.failure
      : undefined;
  const compared = changed !== undefined || (added && !gone && !change.failure);

  const submit = () => {
    setAdded(false);
    void save();
  };
  const discard = () => {
    draft.clear();
    setAdded(false);
    change.dismiss();
    draft.fieldRef.current?.focus();
  };

  const hasRooms = typeof rooms === 'number' && rooms > 0;
  const actions: BarAction[] = [
    {
      id: 'save',
      label: t('hotels.save'),
      busyLabel: t('hotels.saving'),
      disabled: gone || (hotel.name !== undefined && draft.name === hotel.name),
      onPress: submit,
    },
    ...(hotel.name && !gone
      ? [
          {
            id: 'delete',
            label: t('hotels.delete'),
            busyLabel: t('hotels.deleting'),
            variant: 'secondary' as const,
            disabled: hasRooms || refusedForRooms,
            // While the refusal message is on the screen, it says it; once gone, the reason stands under the button.
            reason: (hasRooms || refusedForRooms) && change.failure?.kind !== 'has-rooms' ? t('hotels.roomsForGood') : undefined,
            question: {
              text: t(managesAll ? 'hotels.disappears' : 'hotels.losesName'),
              confirm: t('hotels.delete'),
              keep: t('hotels.keep'),
              about: String(change.conflicts),
            },
            onPress: () => void remove(),
          },
        ]
      : []),
  ];

  const onRead = () => void change.readOnly();
  const message = () => {
    if (!listed) {
      const failure = { action: 'save', kind: 'gone' } as const;

      return { action: 'save', content: <HotelFailure failure={failure} kept={draft.typed} onRead={onRead} /> };
    }
    if (compared) {
      const action = changed?.action === 'delete' ? 'delete' : 'save';

      return {
        action,
        content: (
          <HotelReviewNotice
            action={action}
            differs={differs}
            kind={changed ? (changed.kind === 'named' ? 'named' : 'changed') : 'added'}
            onDiscard={discard}
            typed={draft.typed}
          />
        ),
      };
    }

    return (
      change.failure && {
        action: change.failure.action,
        content: <HotelFailure failure={change.failure} kept={draft.typed} onRead={onRead} />,
      }
    );
  };

  return (
    <PanelBody
      bar={<ActionBar actions={actions} busy={change.busy} message={message()} state={hotel.name} />}
    >
      <NameField
        busy={change.busy !== undefined || gone}
        draft={draft}
        note={t('hotels.seenBy')}
        onSubmit={() => void (!gone && submit())}
        present={compared && differs ? hotel.name : undefined}
        taken={draft.name !== hotel.name && isTaken(draft.name, managed, hotel.hotelId)}
      />
    </PanelBody>
  );
}
