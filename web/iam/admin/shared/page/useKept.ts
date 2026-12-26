import { useRouter } from '@tanstack/react-router';
import { useState } from 'react';

const kept = new Map<string, unknown>();

/** State of a page that is there again when the reader comes back to it. A new visit starts from `initial`. */
export function useKept<Value>(name: string, initial: Value) {
  const router = useRouter();
  const [key] = useState(() => `${router.state.location.state.__TSR_key} ${name}`);
  const [value, setValue] = useState(() => (kept.has(key) ? (kept.get(key) as Value) : initial));

  return [
    value,
    (next: Value) => {
      kept.set(key, next);
      setValue(next);
    },
  ] as const;
}
