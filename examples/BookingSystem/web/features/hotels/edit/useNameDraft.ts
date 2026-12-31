import { useRef, useState } from 'react';

import { nameError } from './nameRules';

/** What is typed into the field of a name. It stays after a refusal; `clear` goes back to the present name. */
export function useNameDraft(present: string, initial?: string) {
  const [draft, setDraft] = useState<string | undefined>(initial);
  const [error, setError] = useState<'empty' | 'long'>();
  const fieldRef = useRef<HTMLInputElement>(null);
  const value = draft ?? present;

  return {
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
    /** A save of this name is done: a draft that still equals it goes, another one stays. */
    clearSent: (sent: string) => {
      if (value.trim() === sent) {
        setDraft(undefined);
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
