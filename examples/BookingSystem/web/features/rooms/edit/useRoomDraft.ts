import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';

import { useHotel } from '../../../shared/hotel';
import { roomPreview, useRooms, type Room } from '../read-model';

export function useRoomDraft(room?: Room) {
  const { hotelId } = useHotel();
  const rooms = useRooms(hotelId);
  const navigate = useNavigate();
  const [name, setName] = useState(room?.name ?? '');
  const [capacity, setCapacity] = useState(room?.capacity ?? 2);
  const [error, setError] = useState<'long' | 'empty' | 'invalid' | 'gone' | 'save' | 'take'>();
  const preview = roomPreview();
  const trimmed = name.trim();
  const duplicate =
    trimmed &&
    rooms.data?.some(
      (other) =>
        other.status === 'Active' &&
        other.roomId !== room?.roomId &&
        other.name.toLowerCase() === trimmed.toLowerCase(),
    );

  function submit(action: 'save' | 'take') {
    if (!preview) return;
    if (action === 'save') {
      if (!trimmed) return setError('empty');
      if (!(capacity >= 1)) return setError('invalid');
      if (preview === 'long' || preview === 'invalid') return setError(preview);
    }
    if (preview === 'gone') return setError('gone');
    if (preview === 'failed') return setError(action);
    void navigate({ to: '/rooms', search: true });
  }

  return {
    name,
    capacity,
    duplicate,
    error,
    submit,
    disabled: !preview || error === 'gone',
    unchanged: room && trimmed === room.name && capacity === room.capacity,
    rename(value: string) {
      setName(value);
      if (error === 'empty' || error === 'long') setError(undefined);
    },
    resize(value: number) {
      setCapacity(value);
      if (error === 'invalid') setError(undefined);
    },
  };
}
