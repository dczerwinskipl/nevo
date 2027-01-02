import { useTranslation } from 'react-i18next';

import { definePanel } from '../../../shared/panel/definePanel';
import { NewRoomPanel } from './NewRoomPanel';

export const newRoomPanel = definePanel({
  id: 'new-room',
  first: 'room',
  steps: { room: { useTitle: () => useTranslation().t('rooms.new'), content: NewRoomPanel } },
});
