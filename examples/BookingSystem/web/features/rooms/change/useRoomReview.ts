import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { handOverMadeUp, MADE_UP_ANSWER_MS, madeUpCapacity, madeUpScenario } from '../../../shared/made-up';
import { useNotify } from '../../../shared/notify';
import { roomsKey, type Room } from '../read-model';

type Action = 'save' | 'take';

interface Review {
  /** Why the user has to look again; missing while the room is what they have seen. */
  kind?: 'changed' | 'added' | 'gone';
  /** The button the message stands above. */
  action: Action;
  /** Counts the changes seen: a question asked before the latest one closes. */
  round: number;
}

/**
 * The open room is not what the user has seen. MADE-UP: the answers come from `shared/made-up` and nothing is sent; the
 * Task that connects rooms reads them from the backend. `added`: the panel was opened by "Add room" for a room that
 * exists. `onGone` keeps the form open for a room that is out of use now.
 */
export function useRoomReview(
  room: Room,
  { added, onSaved, onGone }: { added: boolean; onSaved: () => void; onGone?: () => void },
) {
  const { t } = useTranslation();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const notify = useNotify();
  const [scenario] = useState(madeUpScenario);
  const [review, setReview] = useState<Review>({ kind: added ? 'added' : undefined, action: 'save', round: 0 });
  const [busy, setBusy] = useState<Action>();
  // Leaving the form drops what was handed over to it.
  useEffect(() => () => handOverMadeUp(undefined), []);

  const show = (present: Partial<Room>) =>
    queries.setQueryData<readonly Room[]>(roomsKey(room.hotelId), (rooms) =>
      rooms?.map((one) => (one.roomId === room.roomId ? { ...one, ...present } : one)),
    );
  const found = (kind: 'changed' | 'gone', action: Action) =>
    setReview(({ round }) => ({ kind, action, round: round + 1 }));

  const answer = (action: Action, values: { name: string; capacity: number }) => {
    setBusy(undefined);
    if (scenario === 'gone') {
      onGone?.();
      show({ status: 'Inactive', capacity: madeUpCapacity(room.capacity) });
      found('gone', 'save');
    } else if (scenario === 'changed' && !review.kind) {
      show({ capacity: madeUpCapacity(room.capacity) });
      found('changed', action);
    } else if (action === 'save') {
      show(values);
      onSaved();
      setReview(({ round }) => ({ action, round }));
      notify(t('rooms.saved', { room: values.name }));
    } else {
      onGone?.();
      show({ status: 'Inactive' });
      notify(t('rooms.taken', { room: room.name }));
      void navigate({ to: '/rooms', search: true, resetScroll: false });
    }
  };

  return {
    ...review,
    busy,
    /** Answers the press in place of the backend. `false`: nothing is made up, so the press goes the usual way. */
    press(action: Action, values: { name: string; capacity: number }) {
      if (!scenario) {
        return false;
      }
      if (!busy) {
        setBusy(action);
        setTimeout(() => answer(action, values), MADE_UP_ANSWER_MS);
      }

      return true;
    },
    /** The user takes the present values. */
    dismiss: () => setReview(({ action, round }) => ({ action, round })),
  };
}
