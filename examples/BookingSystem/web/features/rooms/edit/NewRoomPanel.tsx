import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { madeUpRoomDraft } from '../../../shared/made-up';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useRecovery } from '../../../shared/step/useRecovery';
import { useMadeUpAdded } from '../add/useMadeUpAdded';
import { RoomFailure } from './RoomFailure';
import { RoomFields } from './RoomFields';
import { useAddRoom } from './useAddRoom';
import { useRoomChange } from './useRoomChange';
import { useRoomDraft } from './useRoomDraft';

export function NewRoomPanel() {
  const { t } = useTranslation();
  const { hotelId } = useHotel();
  const draft = useRoomDraft(undefined, madeUpRoomDraft());
  const recovery = useRecovery({ done: t('rooms.added', { room: draft.name }), settled: draft.clear });
  const change = useRoomChange();
  const addRoom = useAddRoom(hotelId, draft, change);
  const openAdded = useMadeUpAdded();
  const add = () => {
    if (!openAdded(draft.checked())) {
      void addRoom.add();
    }
  };

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[
            {
              id: 'save',
              label: t('rooms.add'),
              busyLabel: t('rooms.saving'),
              onPress: add,
            },
          ]}
          busy={change.busy ?? (recovery.running ? 'recovery' : undefined)}
          message={
            change.failure
              ? {
                  action: change.failure.action,
                  content: <RoomFailure failure={change.failure} onRead={() => void addRoom.readOnly()} />,
                }
              : undefined
          }
        />
      }
    >
      <div className="grid min-w-0 gap-5">
        <RecoveryNotice action={t('rooms.add')} of={recovery} />
        <RoomFields busy={change.busy !== undefined} draft={draft} onSubmit={add} />
      </div>
    </PanelBody>
  );
}
