import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useRoomReservationsState } from '../../reservations/read-model';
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
  const draft = useRoomDraft(room);
  const change = useRoomChange();
  const saveRoom = useSaveRoom(room, draft, change);
  const deactivate = useDeactivateRoom(room, change, onDeactivated);

  const canReadReservations = may('reservations.read') !== false;
  const stays = useRoomReservationsState(canReadReservations ? room.hotelId : undefined, room.roomId);
  const deactivatedUnread = change.failure?.action === 'take' && change.failure.kind === 'unread';
  const locked = change.failure?.kind === 'inactive' || change.failure?.kind === 'gone' || deactivatedUnread;
  const busy = change.busy !== undefined;

  const actions: BarAction[] = [
    {
      id: 'save',
      label: t('rooms.save'),
      busyLabel: t('rooms.saving'),
      disabled: locked || draft.unchanged,
      onPress: () => void saveRoom(),
    },
    {
      id: 'take',
      label: t('rooms.take'),
      variant: 'secondary',
      disabled: locked || stays.loading,
      question: {
        text: deactivateQuestion(stays.rows, t),
        confirm: t('rooms.confirm'),
        keep: t('rooms.keep'),
      },
      onPress: () => void deactivate.remove(),
    },
  ];

  const onRead = () =>
    void (change.failure?.action === 'take' ? deactivate.readOnly() : change.readOnly(room.hotelId));

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={actions}
          busy={change.busy}
          message={
            change.failure
              ? {
                  action: change.failure.action,
                  content: <RoomFailure failure={change.failure} onRead={onRead} />,
                }
              : undefined
          }
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        <RoomFields busy={busy} draft={draft} onSubmit={() => void (!locked && saveRoom())} />
        <CurrentStays loading={stays.loading} rows={stays.rows} />
      </div>
    </PanelBody>
  );
}
