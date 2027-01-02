import { useRef, useState } from 'react';

import { isRecord } from '../../shared/step/steps';
import { useStepDraft } from '../../shared/step/useStepDraft';
import { nameError } from './nameRules';

/** What a tab keeps of the name of a hotel: what the user typed, and what it belongs to. */
export interface KeptName {
  name: string;
  /** The version the user had seen when they began; none for a hotel without a name. */
  version?: string;
  /** The hotel of the panel, or the id chosen for a new one. */
  hotelId: string;
}

export function keptNameOf(kept: unknown): KeptName | undefined {
  if (!isRecord(kept) || typeof kept.name !== 'string' || typeof kept.hotelId !== 'string') {
    return undefined;
  }

  return { name: kept.name, hotelId: kept.hotelId, version: typeof kept.version === 'string' ? kept.version : undefined };
}

/**
 * What is typed into the field of a name. It stays after a refusal; `clear` goes back to the present name. `of`: the
 * hotel of the panel and its version; without it a new hotel.
 */
export function useNameDraft(present: string, of?: { hotelId: string; version?: string }) {
  const [kept, keep] = useStepDraft(keptNameOf);
  const [draft, setShown] = useState<string | undefined>(kept?.name);
  const [hotelId, setHotelId] = useState(() => of?.hotelId ?? kept?.hotelId ?? crypto.randomUUID());
  const [seen, setSeen] = useState(kept?.version);
  const setDraft = (next: string | undefined) => {
    setShown(next);
    const version = next === undefined ? undefined : (seen ?? of?.version);
    setSeen(version);
    keep(next === undefined ? undefined : { name: next, version, hotelId });
  };
  const [error, setError] = useState<'empty' | 'long'>();
  const fieldRef = useRef<HTMLInputElement>(null);
  const value = draft ?? present;

  return {
    hotelId,
    /** The version the user had seen when they began to type. */
    seen,
    value,
    name: value.trim(),
    error,
    fieldRef,
    /** The user has entered something that no save and no `clear` took back. */
    typed: draft !== undefined,
    change: (next: string) => {
      setDraft(next);
      setError(undefined);
    },
    clear: () => setDraft(undefined),
    /** A save of this name is done: a draft that still equals it goes, another one stays (with a new id for a new hotel). */
    clearSent: (sent: string) => {
      if (value.trim() === sent) {
        if (!of) {
          setHotelId(crypto.randomUUID());
        }
        setDraft(undefined);
      } else if (!of && draft !== undefined) {
        const nextId = crypto.randomUUID();
        setHotelId(nextId);
        keep({ name: draft, version: undefined, hotelId: nextId });
      }
    },
    /** The server does not take the name: the error stands at the field. */
    refuse: (wrong: 'empty' | 'long') => {
      setError(wrong);
      fieldRef.current?.focus();
    },
    /** The name to save, or `undefined` with the error at the field. */
    checked: () => {
      const wrong = nameError(value.trim());
      setError(wrong);
      if (wrong) {
        fieldRef.current?.focus();
      }

      return wrong ? undefined : value.trim();
    },
  };
}

export type NameDraft = ReturnType<typeof useNameDraft>;
