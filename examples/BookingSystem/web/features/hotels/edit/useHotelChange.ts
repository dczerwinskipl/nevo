import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';

import { HOTELS_KEY, type Hotel } from '../read-model';
import { refusalOf, type Refusal } from './hotelRefusal';

export interface Failure {
  /** The button the message stands above. */
  action: string;
  kind: Refusal | 'unread';
}

/**
 * One action on a hotel at a time: what is under way, why it did not happen, and the list read again afterwards, so
 * that a name is at once everywhere.
 */
export function useHotelChange() {
  const queries = useQueryClient();
  const [busy, setBusy] = useState<string>();
  const [failure, setFailure] = useState<Failure>();

  /** Whether the list could be read. */
  const readAgain = () =>
    queries.refetchQueries({ queryKey: HOTELS_KEY }, { throwOnError: true }).then(
      () => true,
      () => false,
    );

  return {
    busy,
    failure,
    readAgain,
    /** Puts a done change into the list before it is read, so the former state does not show again. */
    show: (change: (hotels: readonly Hotel[]) => readonly Hotel[]) =>
      queries.setQueryData<readonly Hotel[]>(HOTELS_KEY, (hotels) => hotels && change(hotels)),
    /** Sends the action. `undefined`: done. */
    async send(action: string, write: () => Promise<void>) {
      setBusy(action);
      setFailure(undefined);
      try {
        await write();
        return undefined;
      } catch (error) {
        return refusalOf(error);
      }
    },
    /** The answer is here. */
    answered(failed?: Failure) {
      setBusy(undefined);
      setFailure(failed);
    },
    /** After a done action: says so at its button when only the reading fails. */
    async read(action: string) {
      if (!(await readAgain())) {
        setFailure({ action, kind: 'unread' });
      }
    },
    async readOnly() {
      if (await readAgain()) {
        setFailure(undefined);
      }
    },
  };
}
