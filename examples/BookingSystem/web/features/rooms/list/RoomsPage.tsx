import { Alert, Button, InformationList, Skeleton } from '@nevo/ui';
import { useNavigate, useRouterState } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { ListWithPanel } from '../../../shared/panel/ListWithPanel';
import { PanelRow } from '../../../shared/panel/PanelRow';
import { useRooms } from '../read-model';
import { roomPanelAt } from './roomPanels';
import { roomsInUse } from './roomsInUse';

export function RoomsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const pathname = useRouterState({ select: (router) => router.location.pathname });
  const { hotelId } = useHotel();
  const rooms = useRooms(hotelId);
  const panel = roomPanelAt(pathname);
  const open = (id: string) =>
    void navigate({ to: '/rooms/$roomId', params: { roomId: id }, search: true, resetScroll: false });

  return (
    <ListWithPanel panel={panel} title={t('rooms.title')}>
      {rooms.data ? (
        <InformationList>
          {roomsInUse(rooms.data).map((room) => (
            <PanelRow
              id={room.roomId}
              key={room.roomId}
              name={room.name}
              onOpen={() => open(room.roomId)}
              selected={panel?.params.id === room.roomId}
            />
          ))}
        </InformationList>
      ) : rooms.isError ? (
        <Alert
          actions={
            <Button size="sm" variant="secondary" onClick={() => void rooms.refetch()}>
              {t('retry')}
            </Button>
          }
          role="alert"
          title={t('rooms.failed')}
          tone="danger"
        />
      ) : (
        <Skeleton className="h-24" />
      )}
    </ListWithPanel>
  );
}
