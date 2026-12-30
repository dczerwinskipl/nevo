import { useRef, useState } from 'react';

import { nameError } from './nameRules';

/** What is typed into the field of a name. It stays after a refusal; `clear` goes back to the present name. */
export function useNameDraft(present: string, initial?: string) {
  const [draft, setDraft] = useState<string | undefined>(initial);
  const [error, setError] = useState<'empty' | 'long'>();
  const field = useRef<HTMLInputElement>(null);
  const value = draft ?? present;

  return {
    value,
    name: value.trim(),
    error,
    field,
    change: (next: string) => {
      setDraft(next);
      setError(undefined);
    },
    clear: () => setDraft(undefined),
    /** The server does not take the name: the error stands at the field. */
    refuse: (wrong: 'empty' | 'long') => {
      setError(wrong);
      field.current?.focus();
    },
    /** The name to save, or `undefined` with the error at the field. */
    checked: () => {
      const wrong = nameError(value.trim());
      setError(wrong);
      if (wrong) {
        field.current?.focus();
      }

      return wrong ? undefined : value.trim();
    },
  };
}

export type NameDraft = ReturnType<typeof useNameDraft>;
