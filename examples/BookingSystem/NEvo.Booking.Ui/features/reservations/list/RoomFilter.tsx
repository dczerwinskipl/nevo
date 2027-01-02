import { Combobox, ComboboxItem } from '@nevo/ui';
import { I18nProvider } from 'react-aria-components';
import { useTranslation } from 'react-i18next';

import { localeOf } from '../../../shared/i18n';
import type { Room } from '../../rooms/read-model';

const ALL = 'all';

export type RoomOption = Pick<Room, 'roomId' | 'name' | 'status'>;

/** One room of the hotel, found by typing. */
export function RoomFilter({
  rooms,
  value,
  disabled,
  onChange,
}: {
  rooms: readonly RoomOption[];
  value?: string;
  disabled: boolean;
  onChange: (roomId: string | undefined) => void;
}) {
  const { t, i18n } = useTranslation();

  return (
    // The messages of the field are those of the application, not of the browser.
    <I18nProvider locale={localeOf(i18n.language)}>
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
    </I18nProvider>
  );
}
