import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel, type ManagedHotel } from '../../../shared/hotel';
import { handOverMadeUp, MADE_UP_ANSWER_MS, madeUpHotelName, madeUpScenario } from '../../../shared/made-up';
import { useNotify } from '../../../shared/notify';
import { HOTELS_KEY, type Hotel } from '../read-model';

type Action = 'save' | 'delete';

interface Review {
  /** Why the user has to look again; missing while the hotel is what they have seen. */
  kind?: 'changed' | 'named' | 'added' | 'gone';
  /** The button the message stands above. */
  action: Action;
  /** Counts the changes seen: a question asked before the latest one closes. */
  round: number;
}

/**
 * The open hotel is not what the user has seen. MADE-UP: the answers come from `shared/made-up` and nothing is sent;
 * the Task that connects hotels reads them from the backend. `added`: the panel was opened by "Add hotel" for a hotel
 * that exists. `named`: somebody named a hotel that had no name.
 */
export function useHotelReview(hotel: ManagedHotel, { added, onSaved }: { added: boolean; onSaved: () => void }) {
  const { t } = useTranslation();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const notify = useNotify();
  const label = useHotelLabel();
  const { managesAll } = useHotel();
  const { hotelId } = hotel;
  const [scenario] = useState(madeUpScenario);
  const [review, setReview] = useState<Review>({ kind: added ? 'added' : undefined, action: 'save', round: 0 });
  const [busy, setBusy] = useState<Action>();
  // Leaving the form drops what was handed over to it.
  useEffect(() => () => handOverMadeUp(undefined), []);

  const show = (name: string | undefined) =>
    queries.setQueryData<readonly Hotel[]>(HOTELS_KEY, (hotels = []) => [
      ...hotels.filter((one) => one.hotelId !== hotelId),
      ...(name === undefined ? [] : [{ hotelId, name }]),
    ]);
  const found = (kind: NonNullable<Review['kind']>, action: Action) =>
    setReview(({ round }) => ({ kind, action, round: round + 1 }));

  const answer = (action: Action, name: string) => {
    setBusy(undefined);
    if (scenario === 'gone') {
      found('gone', 'save');
    } else if (scenario === 'changed' && !review.kind) {
      show(madeUpHotelName(hotel.name));
      found(hotel.name === undefined ? 'named' : 'changed', action);
    } else if (action === 'save') {
      show(name);
      onSaved();
      setReview(({ round }) => ({ action, round }));
      notify(t('hotels.saved', { name }));
    } else {
      if (managesAll) {
        void navigate({ to: '/hotels', search: true, resetScroll: false });
      }
      show(undefined);
      onSaved();
      setReview(({ round }) => ({ action: 'save', round }));
      notify(t(managesAll ? 'hotels.deleted' : 'hotels.nameRemoved', { name: label(hotelId, hotel.name) }));
    }
  };

  return {
    ...review,
    busy,
    /** Answers the press in place of the backend. `false`: nothing is made up, so the press goes the usual way. */
    press(action: Action, name: string) {
      if (!scenario) {
        return false;
      }
      if (!busy) {
        setBusy(action);
        setTimeout(() => answer(action, name), MADE_UP_ANSWER_MS);
      }

      return true;
    },
    /** The user takes the present name. */
    dismiss: () => setReview(({ action, round }) => ({ action, round })),
  };
}
