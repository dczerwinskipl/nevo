import { useNavigate, useRouterState } from '@tanstack/react-router';
import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, type ManagedHotel } from '../../../shared/hotel';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useRoomCount } from '../useRoomCount';
import { HotelFailure } from './HotelFailure';
import { NameField } from './NameField';
import { isTaken } from './nameRules';
import { useDeleteHotel } from './useDeleteHotel';
import { useHotelChange } from './useHotelChange';
import { useNameDraft } from './useNameDraft';
import { useSaveName } from './useSaveName';

/** A hotel of the list: its name, and deleting it when it has one. */
export function HotelForm({ hotel }: { hotel: ManagedHotel }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { managed, managesAll } = useHotel();
  const initialDraft = useRouterState({
    select: ({ location }) => (location.state as { draftName?: string } | undefined)?.draftName,
  });
  useEffect(() => {
    if (initialDraft !== undefined) {
      void navigate({
        to: '/hotels/$hotelId',
        params: { hotelId: hotel.hotelId },
        search: true,
        replace: true,
        resetScroll: false,
        state: {} as never,
      });
    }
  }, [hotel.hotelId, initialDraft, navigate]);
  const rooms = useRoomCount(hotel);
  const draft = useNameDraft(hotel.name ?? '', initialDraft);
  const change = useHotelChange();
  const save = useSaveName(hotel, draft, change);
  const { remove, refusedForRooms } = useDeleteHotel(hotel, change, draft.clear);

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
            // While the refusal message is on the screen, it says it; once gone, the reason stands under the button.
            reason: (hasRooms || refusedForRooms) && change.failure?.kind !== 'has-rooms' ? t('hotels.roomsForGood') : undefined,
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
        taken={draft.name !== hotel.name && isTaken(draft.name, managed, hotel.hotelId)}
      />
    </PanelBody>
  );
}
