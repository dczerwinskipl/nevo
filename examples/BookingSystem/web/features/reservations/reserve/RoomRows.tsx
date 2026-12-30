import { Icon, InformationList, Typography } from '@nevo/ui';
import { User } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { PanelRow } from '../../../shared/panel/PanelRow';
import type { Room } from '../../rooms/read-model';

/** Rooms that can be chosen: the name and for how many people. */
export function RoomRows({ rooms, onChoose }: { rooms: readonly Room[]; onChoose: (roomId: string) => void }) {
  const { t } = useTranslation();

  // Out by the inset of its rows, so that the names start where the headings do.
  return (
    <InformationList className="-mx-2">
      {rooms.map((room) => (
        <PanelRow
          id={room.roomId}
          key={room.roomId}
          name={room.name}
          onOpen={() => onChoose(room.roomId)}
          selected={false}
          trailing={
            <Typography as="span" className="inline-flex items-center gap-1 text-content-secondary tabular-nums" variant="body-sm">
              <Icon decorative name={User} />
              <span aria-hidden>{room.capacity}</span>
              <span className="sr-only">{t('reservations.forPeople', { count: room.capacity })}</span>
            </Typography>
          }
        />
      ))}
    </InformationList>
  );
}
