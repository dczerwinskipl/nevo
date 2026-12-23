/** Copied from SpecFlow `app/navigation/useNavigationFocus.ts`, without the `#hash` sections. */
import { useAppNavigation } from '@nevo/ui';
import { useRouter } from '@tanstack/react-router';
import { useEffect } from 'react';

/** Route commits dismiss an open Drawer and move the focus to the title of the new page. */
export function useNavigationFocus() {
  const router = useRouter();
  const { closeNavigation, navigationOpen } = useAppNavigation();
  useEffect(
    () =>
      router.subscribe('onResolved', ({ pathChanged }) => {
        if (navigationOpen) {
          closeNavigation(
            pathChanged
              ? () => document.querySelector<HTMLElement>('[data-workspace-active="true"] h1')
              : undefined,
          );
        }
      }),
    [router, closeNavigation, navigationOpen],
  );
}
