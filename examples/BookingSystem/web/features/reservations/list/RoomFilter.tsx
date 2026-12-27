import { Combobox, ComboboxItem } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import type { Room } from '../../rooms/read-model';

const ALL = 'all';

/** One room of the hotel, found by typing. */
export function RoomFilter({
  rooms,
  value,
  disabled,
  onChange,
}: {
  rooms: readonly Room[];
  value?: string;
  disabled: boolean;
  onChange: (roomId: string | undefined) => void;
}) {
  const { t } = useTranslation();

  return (
    <Combobox
      aria-label={t('reservations.room')}
      disabled={disabled}
      labels={{ showOptions: t('reservations.showRooms'), noResults: t('reservations.noSuchRoom') }}
      menuTrigger="focus"
      onValueChange={(roomId) => onChange(roomId === null || roomId === ALL ? undefined : roomId)}
      placeholder={t('reservations.allRooms')}
      value={value ?? null}
    >
      <ComboboxItem value={ALL}>{t('reservations.allRooms')}</ComboboxItem>
      {rooms.map((room) => (
        <ComboboxItem key={room.roomId} value={room.roomId}>
          {room.status === 'Inactive' ? t('reservations.outOfUse', { room: room.name }) : room.name}
        </ComboboxItem>
      ))}
    </Combobox>
  );
}
