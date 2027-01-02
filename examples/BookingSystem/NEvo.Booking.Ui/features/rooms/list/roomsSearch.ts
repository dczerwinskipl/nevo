/** The parameters of the address of Rooms, as the route checks them. */
export interface RoomsSearch {
  view?: 'inactive';
  /** What is searched for. */
  q?: string;
}

/** A wrong value is there without a value, so that it does not come back from the address. */
export function roomsSearch(raw: Record<string, unknown>): RoomsSearch {
  const { view, q } = raw;
  // The router reads `?q=7` as a number and `?q=true` as a boolean.
  const searched = typeof q === 'string' || typeof q === 'number' || typeof q === 'boolean';

  return {
    ...('view' in raw && { view: view === 'inactive' ? view : undefined }),
    ...('q' in raw && { q: searched ? String(q) : undefined }),
  };
}
