import { useNavigate, useRouterState } from '@tanstack/react-router';

import { listAddressOf, searchOf, type ListAddress } from './listAddress';

/** The tab and the filters of the address and the way to change them; an open panel stays. */
export function useListAddress() {
  const navigate = useNavigate();
  const search = useRouterState({ select: (router) => router.location.search });
  const change = (changes: Partial<ListAddress>) =>
    void navigate({
      to: '.',
      search: ((previous: object) => ({ ...previous, ...searchOf(changes) })) as never,
      replace: true,
      resetScroll: false,
    });

  return { address: listAddressOf(search), change };
}
