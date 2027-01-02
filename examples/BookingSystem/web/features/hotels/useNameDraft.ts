import { useRef, useState } from 'react';

import type { Answer } from '../../shared/api/answer';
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
 * What is typed into the field of a name. Owned by the step store so a done operation settles the draft even after a
 * layout rebuild (F1). `of`: the hotel of the panel and its version; without it a new hotel.
 */
export function useNameDraft(present: string, of?: { hotelId: string; version?: string }) {
  const [kept, keep] = useStepDraft(keptNameOf);
  const [fallbackId, setFallbackId] = useState(() => of?.hotelId ?? crypto.randomUUID());
  const hotelId = of?.hotelId ?? kept?.hotelId ?? fallbackId;
  const draft = kept?.name;
  const seen = kept?.version;
  const setDraft = (next: string | undefined) => {
    const version = next === undefined ? undefined : (seen ?? of?.version);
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
    /**
     * A save of this name is done: a draft that still equals it goes, another one stays (with a new id for a new
     * hotel, or updated to the version this save produced when nobody else changed it).
     */
    clearSent: (sent: string, outcome?: 'done' | 'changed', answer?: Answer) => {
      if (draft === undefined || draft.trim() === sent) {
        if (!of) {
          setFallbackId(crypto.randomUUID());
        }
        keep(undefined);
      } else if (!of) {
        const nextId = crypto.randomUUID();
        setFallbackId(nextId);
        keep({ name: draft, version: undefined, hotelId: nextId });
      } else if (outcome === 'done' && answer?.kind === 'done' && answer.version) {
        keep({ name: draft, version: answer.version, hotelId });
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
