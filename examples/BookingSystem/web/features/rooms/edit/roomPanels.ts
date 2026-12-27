import { useTranslation } from 'react-i18next';

import { definePanel } from '../../../shared/panel/definePanel';
import { NewRoomPanel } from './NewRoomPanel';
import { RoomPanel, useRoomTitle } from './RoomPanel';

export const roomPanel = definePanel({
  id: 'room',
  first: 'room',
  steps: { room: { useTitle: useRoomTitle, content: RoomPanel } },
});

export const newRoomPanel = definePanel({
  id: 'new-room',
  first: 'room',
  steps: { room: { useTitle: () => useTranslation().t('rooms.new'), content: NewRoomPanel } },
});
