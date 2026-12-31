import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { madeUpTypedFor } from '../../../shared/made-up';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useRoomReservationsState } from '../../reservations/read-model';
import { differencesOf } from '../change/differencesOf';
import { RoomReviewNotice } from '../change/RoomReviewNotice';
import { useRoomReview } from '../change/useRoomReview';
import type { Room } from '../read-model';
import { CurrentStays } from './CurrentStays';
import { deactivateQuestion } from './deactivateQuestion';
import { RoomFailure } from './RoomFailure';
import { RoomFields } from './RoomFields';
import { useDeactivateRoom } from './useDeactivateRoom';
import { useRoomChange } from './useRoomChange';
import { useRoomDraft } from './useRoomDraft';
import { useSaveRoom } from './useSaveRoom';

export function RoomEditForm({ room, onDeactivated }: { room: Room; onDeactivated?: () => void }) {
  const { t } = useTranslation();
  const { may } = useHotel();
  const [added] = useState(() => madeUpTypedFor(room.roomId));
  const draft = useRoomDraft(room, added);
  const change = useRoomChange();
  const saveRoom = useSaveRoom(room, draft, change);
  const deactivate = useDeactivateRoom(room, change, onDeactivated);
  const review = useRoomReview(room, { added: added !== undefined, onSaved: draft.clear, onGone: onDeactivated });

  const canReadReservations = may('reservations.read') !== false;
  const stays = useRoomReservationsState(canReadReservations ? room.hotelId : undefined, room.roomId);
  const deactivatedUnread = change.failure?.action === 'take' && change.failure.kind === 'unread';
  const gone = review.kind === 'gone';
  const locked = change.failure?.kind === 'inactive' || change.failure?.kind === 'gone' || deactivatedUnread || gone;
  const busy = change.busy ?? review.busy;
  const differences = review.kind ? differencesOf(draft, room) : undefined;
  const differs = differences?.name !== undefined || differences?.capacity !== undefined;

  const save = () => {
    const values = draft.checked();
    if (values && !review.press('save', values)) {
      void saveRoom();
    }
  };

  const actions: BarAction[] = [
    {
      id: 'save',
      label: t('rooms.save'),
      busyLabel: t('rooms.saving'),
      disabled: locked || draft.unchanged,
      onPress: save,
    },
    ...(gone
      ? []
      : [
          {
            id: 'take',
            label: t('rooms.take'),
            variant: 'secondary' as const,
            disabled: locked || stays.loading,
            question: {
              text: deactivateQuestion(stays.rows, t),
              confirm: t('rooms.confirm'),
              keep: t('rooms.keep'),
              about: String(review.round),
            },
            onPress: () => {
              if (!review.press('take', draft)) {
                void deactivate.remove();
              }
            },
          },
        ]),
  ];

  const onRead = () =>
    void (change.failure?.action === 'take' ? deactivate.readOnly() : change.readOnly(room.hotelId));
  const discard = () => {
    draft.clear();
    review.dismiss();
    draft.nameField.current?.focus();
  };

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
                    <RoomReviewNotice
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
                  content: <RoomFailure failure={change.failure} onRead={onRead} />,
                }
          }
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        <RoomFields
          busy={busy !== undefined}
          draft={draft}
          locked={gone}
          onSubmit={() => void (!locked && save())}
          present={differences}
        />
        <CurrentStays loading={stays.loading} rows={stays.rows} />
      </div>
    </PanelBody>
  );
}
