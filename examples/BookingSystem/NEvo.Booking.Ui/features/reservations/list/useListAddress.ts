import { useNavigate, useSearch } from '@tanstack/react-router';

import { listAddressOf, searchOf, type ListAddress } from './listAddress';

/** The tab and the filters of the address and the way to change them; an open panel stays. */
export function useListAddress() {
  const navigate = useNavigate();
  const search = useSearch({ strict: false });
  const change = (changes: Partial<ListAddress>) =>
    void navigate({
      to: '.',
      search: (previous: object) => ({ ...previous, ...searchOf(changes) }),
      replace: true,
      resetScroll: false,
    });

  return { address: listAddressOf(search), change };
}
