import { Alert, Button, EmptyState, Skeleton } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { DoorOpen } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { isForbidden } from '../../../shared/api/refusal';
import { useHotel } from '../../../shared/hotel';
import type { PanelParams } from '../../../shared/panel/panel';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { useRooms } from '../read-model';
import { RoomEditForm } from './RoomEditForm';

/** The room of the panel among those of the chosen hotel. */
function useRoom({ id }: PanelParams) {
  const rooms = useRooms(useHotel().hotelId);
  const data = isForbidden(rooms.error) ? undefined : rooms.data;

  return { rooms, data, room: data?.find((room) => room.roomId === id) };
}

export function useRoomTitle(params: PanelParams) {
  const { t } = useTranslation();

  return useRoom(params).room?.name ?? t('rooms.one');
}

/** A room the chosen hotel does not have counts as not there; the hotel stays. */
export function RoomPanel({ params }: { params: PanelParams }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { rooms, data, room } = useRoom(params);
  const [deactivatedId, setDeactivatedId] = useState<string>();

  if (room && (room.status === 'Active' || deactivatedId === room.roomId)) {
    return <RoomEditForm key={room.roomId} room={room} onDeactivated={() => setDeactivatedId(room.roomId)} />;
  }

  return (
    <PanelBody>
      {room ? (
        <Alert title={t('rooms.gone')} tone="attention" />
      ) : data ? (
        <EmptyState
          actions={
            <Button variant="secondary" onClick={() => void navigate({ to: '/rooms', search: true })}>
              {t('rooms.back')}
            </Button>
          }
          icon={DoorOpen}
          title={t('rooms.notHere')}
          variant="pane"
        />
      ) : rooms.isError ? (
        <Alert
          actions={
            <Button size="sm" variant="secondary" onClick={() => void rooms.refetch()}>
              {t('retry')}
            </Button>
          }
          role="alert"
          title={t(isForbidden(rooms.error) ? 'noLongerAllowed.title' : 'rooms.failed')}
          tone="danger"
        >
          {isForbidden(rooms.error) ? t('noLongerAllowed.hint') : undefined}
        </Alert>
      ) : (
        <Skeleton className="h-24" />
      )}
    </PanelBody>
  );
}
