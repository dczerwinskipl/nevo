import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useRoomReservationsState } from '../../reservations/read-model';
import { useAddedRoom } from '../add/useAddedRoom';
import { differencesOf } from '../change/differencesOf';
import { RoomReviewNotice } from '../change/RoomReviewNotice';
import type { Room } from '../read-model';
import { CurrentStays } from './CurrentStays';
import { deactivateQuestion } from './deactivateQuestion';
import { RoomFailure } from './RoomFailure';
import { RoomFields } from './RoomFields';
import { useDeactivateRoom } from './useDeactivateRoom';
import { useRoomChange } from './useRoomChange';
import type { RoomDraft } from './useRoomDraft';
import { useSaveRoom } from './useSaveRoom';

export function RoomEditForm({
  room,
  draft,
  added,
  takenHere,
  onDeactivated,
}: {
  room: Room;
  draft: RoomDraft;
  /** The panel was opened by "Add room" for a room that exists. */
  added: boolean;
  /** The user took the room out of use from this panel. */
  takenHere: boolean;
  onDeactivated: () => void;
}) {
  const { t } = useTranslation();
  const { may } = useHotel();
  const change = useRoomChange();
  const saveRoom = useSaveRoom(room, draft, change);
  const deactivate = useDeactivateRoom(room, change, onDeactivated);
  const addedRoom = useAddedRoom(added, draft.clear);

  const canReadReservations = may('reservations.read') !== false;
  const stays = useRoomReservationsState(canReadReservations ? room.hotelId : undefined, room.roomId);
  const deactivatedUnread = change.failure?.action === 'take' && change.failure.kind === 'unread';
  // Somebody else took it out of use: said by a refusal, or by a later reading of the rooms.
  const inactive = change.failure?.kind === 'inactive' || (room.status === 'Inactive' && !takenHere);
  const gone = inactive || change.failure?.kind === 'gone';
  const locked = gone || deactivatedUnread;
  const busy = change.busy !== undefined;
  const changed = change.failure?.kind === 'changed' && !inactive ? change.failure : undefined;
  const differences = changed || inactive || addedRoom.added ? differencesOf(draft, room) : undefined;
  const differs = differences?.name !== undefined || differences?.capacity !== undefined;

  const save = () => {
    const values = draft.checked();
    if (values && !addedRoom.press('save', values.name)) {
      void saveRoom();
    }
  };

  const take: BarAction = {
    id: 'take',
    label: t('rooms.take'),
    variant: 'secondary',
    disabled: locked || stays.loading,
    question: {
      text: deactivateQuestion(stays.rows, t),
      confirm: t('rooms.confirm'),
      keep: t('rooms.keep'),
      about: String(change.conflicts),
    },
    onPress: () => {
      if (!addedRoom.press('take', room.name)) {
        void deactivate.remove();
      }
    },
  };
  const actions: BarAction[] = [
    {
      id: 'save',
      label: t('rooms.save'),
      busyLabel: t('rooms.saving'),
      disabled: locked || draft.unchanged,
      onPress: save,
    },
    ...(gone ? [] : [take]),
  ];

  const onRead = () =>
    void (change.failure?.action === 'take' ? deactivate.readOnly() : change.readOnly(room.hotelId));
  const discard = () => {
    draft.clear();
    addedRoom.dismiss();
    change.dismiss();
    draft.nameRef.current?.focus();
  };

  const message = () => {
    if (inactive) {
      const failure = { action: 'save', kind: 'inactive' } as const;

      return { action: 'save', content: <RoomFailure failure={failure} kept={draft.typed} onRead={onRead} /> };
    }
    if (changed || (addedRoom.added && !change.failure)) {
      const action = changed?.action ?? 'save';

      return {
        action,
        content: (
          <RoomReviewNotice
            action={action}
            differs={differs}
            kind={changed ? 'changed' : 'added'}
            onDiscard={discard}
            typed={draft.typed}
          />
        ),
      };
    }

    return (
      change.failure && {
        action: change.failure.action,
        content: <RoomFailure failure={change.failure} kept={draft.typed} onRead={onRead} />,
      }
    );
  };

  return (
    <PanelBody bar={<ActionBar actions={actions} busy={change.busy} message={message()} />}>
      <div className="grid min-w-0 gap-5">
        <RoomFields
          busy={busy}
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
