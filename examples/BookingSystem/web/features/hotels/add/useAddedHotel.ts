import { useNavigate, useRouterState } from '@tanstack/react-router';
import { useEffect, useState } from 'react';

/**
 * A panel that "Add hotel" opened for a hotel that was added already, with the name typed there: `added` until a done
 * action or "Use present values" settles it.
 */
export function useAddedHotel(hotelId: string) {
  const navigate = useNavigate();
  const inHistory = useRouterState({ select: ({ location }) => location.state.draftName });
  const [handed] = useState(inHistory);
  const [added, setAdded] = useState(inHistory !== undefined);
  // Taken out of the history: going back to this address must not bring the typed name again.
  useEffect(() => {
    if (inHistory !== undefined) {
      void navigate({
        to: '/hotels/$hotelId',
        params: { hotelId },
        search: true,
        replace: true,
        resetScroll: false,
        state: {},
      });
    }
  }, [hotelId, inHistory, navigate]);

  return { handed, added, dismiss: () => setAdded(false) };
}
