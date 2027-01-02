import { definePanel } from '../../../shared/panel/definePanel';
import { RoomPanel, useRoomTitle } from './RoomPanel';

export const roomPanel = definePanel({
  id: 'room',
  first: 'room',
  steps: { room: { useTitle: useRoomTitle, content: RoomPanel } },
});
