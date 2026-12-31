import { useNavigate, useRouterState } from '@tanstack/react-router';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, type ManagedHotel } from '../../../shared/hotel';
import { madeUpTypedFor } from '../../../shared/made-up';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { HotelReviewNotice } from '../name/HotelReviewNotice';
import { useHotelReview } from '../name/useHotelReview';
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
  const [added] = useState(() => madeUpTypedFor(hotel.hotelId));
  const draft = useNameDraft(hotel.name ?? '', initialDraft ?? added?.name);
  const change = useHotelChange();
  const save = useSaveName(hotel, draft, change);
  const { remove, refusedForRooms } = useDeleteHotel(hotel, change, draft.clear);

  const review = useHotelReview(hotel, { added: added !== undefined, onSaved: draft.clear });
  const gone = review.kind === 'gone';
  const busy = change.busy ?? review.busy;
  const differs = draft.name !== (hotel.name ?? '');
  const submit = () => {
    const name = draft.checked();
    if (name !== undefined && !review.press('save', name)) {
      void save();
    }
  };
  const discard = () => {
    draft.clear();
    review.dismiss();
    draft.field.current?.focus();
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
              about: String(review.round),
            },
            onPress: () => {
              if (!review.press('delete', draft.name)) {
                void remove();
              }
            },
          },
        ]
      : []),
  ];

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={actions}
          busy={busy}
          message={
            review.kind
              ? {
                  action: review.action,
                  content: (
                    <HotelReviewNotice
                      action={review.action}
                      differs={differs}
                      kind={review.kind}
                      onDiscard={discard}
                      typed={differs}
                    />
                  ),
                }
              : change.failure && {
                  action: change.failure.action,
                  content: <HotelFailure failure={change.failure} onRead={() => void change.readOnly()} />,
                }
          }
          state={hotel.name}
        />
      }
    >
      <NameField
        busy={busy !== undefined || gone}
        draft={draft}
        note={t('hotels.seenBy')}
        onSubmit={() => void (!gone && submit())}
        present={review.kind && !gone && differs ? hotel.name : undefined}
        taken={draft.name !== hotel.name && isTaken(draft.name, managed, hotel.hotelId)}
      />
    </PanelBody>
  );
}
