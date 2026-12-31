import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { handOverMadeUp } from '../../../shared/made-up';
import { useNotify } from '../../../shared/notify';

/**
 * The panel "Add room" opened for a room that exists already. MADE-UP: nothing is sent from this panel; the Task that
 * connects rooms sends "Save changes" with the version of the room shown. `handed`: what was typed into "Add room".
 */
export function useAddedRoom(handed: boolean, onSaved: () => void) {
  const { t } = useTranslation();
  const notify = useNotify();
  const [added, setAdded] = useState(handed);
  // Leaving the form drops what was handed over to it.
  useEffect(() => () => handOverMadeUp(undefined), []);

  return {
    added,
    /** The user takes the present values. */
    dismiss: () => setAdded(false),
    /** Answers the press in place of the backend. `false`: the panel is a usual one. */
    press(action: 'save' | 'take', name: string) {
      if (!handed) {
        return false;
      }
      if (action === 'save') {
        setAdded(false);
        onSaved();
        notify(t('rooms.saved', { room: name }));
      }

      return true;
    },
  };
}
