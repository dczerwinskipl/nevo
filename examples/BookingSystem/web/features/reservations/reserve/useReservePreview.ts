import { useQueryClient } from '@tanstack/react-query';
import { useNavigate, useRouter } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { freeRoomsKey } from '../../rooms/read-model';
import { canPreviewReserve, previewReserve } from '../api';
import { readListsAgain } from '../read-model';
import type { Stay } from './stayDays';
import { CHOOSE } from './useStay';

export function useReservePreview(hotelId: string | undefined, stay: Stay) {
  const navigate = useNavigate();
  const router = useRouter();
  const notify = useNotify();
  const { t } = useTranslation();
  const queries = useQueryClient();
  const [status, setStatus] = useState<'busy' | 'failed' | 'forbidden'>();

  async function reserve(room: { roomId: string; name: string }) {
    if (!hotelId || status === 'busy') return;
    const from = router.state.location;
    setStatus('busy');
    const reservationId = crypto.randomUUID();
    const result = await previewReserve({
      reservationId, hotelId, roomId: room.roomId,
      start: stay.arrival.toString(), end: stay.departure.toString(),
    }, room.name);
    if (result === 'rights') {
      setStatus('forbidden');
      void queries.invalidateQueries({ queryKey: ['my-rights', 'reservations'] });
      return;
    }
    if (result === 'failed' || result === 'forbidden' || !result) {
      setStatus(result);
      return;
    }
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
    if (result === 'held') void readListsAgain(queries, hotelId);
    if (router.state.location !== from) {
      if (result === 'held') notify(t('reservations.waitingDone'));
      return;
    }
    if (result !== 'held') {
      void navigate({
        to: CHOOSE, replace: true, resetScroll: false, search: true,
        state: { refusal: result, room: room.name } as never,
      });
      return;
    }
    void navigate({
      to: '/reservations/$reservationId', params: { reservationId }, replace: true, resetScroll: false,
      state: { reservedAgain: { id: reservationId, room: room.name } } as never,
    });
  }

  return { reserve, enabled: canPreviewReserve(), status };
}
