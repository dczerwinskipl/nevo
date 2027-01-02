import { Alert } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar, type BarAction } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RetryButton } from '../../../shared/panel/RetryButton';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRoomReservationsState } from '../../reservations/read-model';
import { roomEditOf } from '../change/roomEditOf';
import { RoomReviewNotice } from '../change/RoomReviewNotice';
import { useSaveRoom } from '../change/useSaveRoom';
import { useAfterRoomChange, type Room } from '../read-model';
import { RoomFailure } from '../RoomFailure';
import { RoomFields } from '../RoomFields';
import { useRoomStep } from '../roomStep';
import { deactivateQuestion } from '../take-out-of-use/deactivateQuestion';
import { useDeactivateRoom } from '../take-out-of-use/useDeactivateRoom';
import type { RoomDraft } from '../useRoomDraft';
import { CurrentStays } from './CurrentStays';
import { roomNoticeOf } from './roomNotice';
import { useRoomRecovery } from './useRoomRecovery';

export function RoomEditForm({
  room,
  draft,
  added,
  dismissAdded,
  takenHere,
  onDeactivated,
}: {
  room: Room;
  draft: RoomDraft;
  /** The panel was opened by "Add room" for a room that exists (S6). */
  added: boolean;
  dismissAdded: () => void;
  /** The user took the room out of use from this panel. */
  takenHere: boolean;
  onDeactivated: () => void;
}) {
  const { t } = useTranslation();
  const { may, retryRights } = useHotel();
  const { readAgain } = useAfterRoomChange();
  const rightsUnknown = may('rooms.read') === undefined || may('rooms.manage') === undefined;
  const edit = roomEditOf(
    draft.typed ? { ...draft.touched, version: draft.seen } : undefined,
    room,
    { rightsKnown: !rightsUnknown },
  );
  const stepState = useRoomStep({ changedSinceSeen: edit.changedSinceSeen });
  const saveRoom = useSaveRoom(room, edit, draft, stepState, dismissAdded);
  const deactivate = useDeactivateRoom(room, stepState, onDeactivated);
  const canReadReservations = may('reservations.read') !== false;
  const stays = useRoomReservationsState(canReadReservations ? room.hotelId : undefined, room.roomId);
  const deactivatedUnread = stepState.failure?.action === 'take' && stepState.failure.kind === 'unread';
  const busy = stepState.busy !== undefined;
  const notice = roomNoticeOf({
    status: room.status,
    takenHere,
    failure: stepState.failure,
    reviewing: stepState.reviewing,
    added,
    busy,
  });
  const inactive = notice.kind === 'inactive';
  const gone = inactive || stepState.failure?.kind === 'gone';
  const locked = gone || deactivatedUnread;
  const recovery = useRoomRecovery({ name: room.name, draft, stepState });
  const differences = notice.compare ? edit.differs : undefined;
  const differs = differences?.name !== undefined || differences?.capacity !== undefined;

  const save = () => void saveRoom();

  const take: BarAction = {
    id: 'take',
    label: t('rooms.take'),
    variant: 'secondary',
    disabled: locked || rightsUnknown || stays.loading,
    question: {
      text: deactivateQuestion(stays.rows, t),
      confirm: t('rooms.confirm'),
      keep: t('rooms.keep'),
      about: `${room.version}:${stepState.conflicts}`,
    },
    onPress: () => void deactivate.remove(),
  };
  const actions: BarAction[] = [
    {
      id: 'save',
      label: t('rooms.save'),
      busyLabel: t('rooms.saving'),
      disabled: locked || edit.send === undefined,
      onPress: save,
    },
    ...(gone ? [] : [take]),
  ];

  const onRead = () => {
    if (stepState.failure?.action === 'take') {
      void deactivate.readOnly();
      return;
    }
    const pressed = stepState.press();
    void readAgain(room.hotelId).then((read) => {
      if (read && !pressed.overtaken() && !pressed.left()) {
        stepState.setFailure(undefined);
      }
    });
  };
  const discard = () => {
    draft.clear();
    dismissAdded();
    stepState.dismiss();
    draft.nameRef.current?.focus();
  };

  const message = () => {
    switch (notice.kind) {
      case 'none':
        return undefined;
      case 'inactive': {
        const failure = { action: 'save', kind: 'inactive' } as const;

        return { action: 'save', content: <RoomFailure failure={failure} kept={draft.typed} onRead={onRead} /> };
      }
      case 'failure':
        return {
          action: notice.failure.action,
          content: (
            <RoomFailure
              failure={notice.failure}
              kept={draft.typed}
              onDiscard={notice.compare && draft.typed && differs ? discard : undefined}
              onRead={onRead}
            />
          ),
        };
      default:
        return {
          action: notice.action,
          content: (
            <RoomReviewNotice
              action={notice.action}
              differs={differs}
              kind={notice.kind}
              onDiscard={discard}
              typed={draft.typed}
            />
          ),
        };
    }
  };

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={actions}
          busy={stepState.busy ?? (recovery.running ? 'recovery' : undefined)}
          message={message()}
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        {rightsUnknown ? (
          <Alert
            actions={retryRights ? <RetryButton onRetry={retryRights} /> : undefined}
            role="alert"
            title={t('rooms.failed')}
            tone="danger"
          />
        ) : (
          <RecoveryNotice of={recovery} />
        )}
        <RoomFields
          busy={busy || recovery.running}
          draft={draft}
          locked={gone || rightsUnknown}
          onSubmit={() => void (!locked && save())}
          present={differences}
        />
        <CurrentStays loading={stays.loading} rows={stays.rows} />
      </div>
    </PanelBody>
  );
}
