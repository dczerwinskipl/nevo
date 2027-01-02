import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RecoveryNotice } from '../../../shared/step/RecoveryNotice';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { useMadeUpAdded } from '../add/useMadeUpAdded';
import { RoomFailure } from './RoomFailure';
import { RoomFields } from './RoomFields';
import { UnsavableRoom } from './UnsavableRoom';
import { useAddRoom } from './useAddRoom';
import { useRoomChange } from './useRoomChange';
import { keptRoomOf, useRoomDraft } from './useRoomDraft';
import { useAddRoomRecovery } from './useRoomRecovery';

export function NewRoomPanel() {
  const { t } = useTranslation();
  const { hotelId, may } = useHotel();
  const step = useStep();
  const store = useStepStore();
  const kept = keptRoomOf(store.draft(step));
  // Adding needs both rights of Rooms, in the hotel the room was typed for.
  const lost =
    may('rooms.read') === false ||
    may('rooms.manage') === false ||
    (kept?.hotelId !== undefined && kept.hotelId !== hotelId);
  useEffect(() => {
    if (lost) {
      store.forget(step);
    }
  }, [lost, store, step]);

  return kept && lost ? <UnsavableRoom title={t('noLongerAllowed.title')} typed={kept} /> : <NewRoomForm />;
}

function NewRoomForm() {
  const { t } = useTranslation();
  const { hotelId } = useHotel();
  const draft = useRoomDraft();
  const change = useRoomChange();
  const recovery = useAddRoomRecovery(draft, change);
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
        <RecoveryNotice of={recovery} />
        <RoomFields busy={change.busy !== undefined || recovery.running} draft={draft} onSubmit={add} />
      </div>
    </PanelBody>
  );
}
