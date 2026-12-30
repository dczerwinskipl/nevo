import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { RoomFailure } from './RoomFailure';
import { RoomFields } from './RoomFields';
import { useAddRoom } from './useAddRoom';
import { useRoomChange } from './useRoomChange';
import { useRoomDraft } from './useRoomDraft';

export function NewRoomPanel() {
  const { t } = useTranslation();
  const { hotelId } = useHotel();
  const draft = useRoomDraft();
  const change = useRoomChange();
  const addRoom = useAddRoom(hotelId, draft, change);

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={[
            {
              id: 'save',
              label: t('rooms.add'),
              busyLabel: t('rooms.saving'),
              onPress: () => void addRoom.add(),
            },
          ]}
          busy={change.busy}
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
      <RoomFields busy={change.busy !== undefined} draft={draft} onSubmit={() => void addRoom.add()} />
    </PanelBody>
  );
}
