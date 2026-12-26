import { useKept } from './useKept';

/** The filters of a list, there again when the reader comes back to it. */
export function useFilters<Filters extends object>(initial: Filters) {
  const [value, setValue] = useKept('filters', initial);

  return {
    value,
    change: (next: Partial<Filters>) => setValue({ ...value, ...next }),
    clear: () => setValue(initial),
  };
}
