import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';

import { readAgain, type Reservation } from '../read-model';
import { changeDates, type DateChoice } from './api';

export function useDatePreview(row: Reservation) {
  const navigate = useNavigate();
  const queries = useQueryClient();
  const [notice, setNotice] = useState<string>();
  const address = '/reservations/' + row.reservationId;

  return {
    notice,
    clear: () => setNotice(undefined),
    open: () => void navigate({ to: address + '/dates', search: true }),
    run: async (choice: DateChoice) => {
      const result = changeDates(row, choice);
      if (result === 'failed' || result === 'refused') {
        setNotice(result);
        return;
      }
      await readAgain(queries, row.hotelId);
      if (typeof choice === 'object') {
        void navigate({ to: address, search: true, replace: true });
      } else {
        setNotice(result === 'changed' ? result : choice === 'keep' ? 'kept' : 'confirmed');
      }
    },
  };
}
