import { useAppNavigationFocus } from '@nevo/ui';
import { useRouter } from '@tanstack/react-router';
import { useEffect } from 'react';

/** Tells the shell about every new page, so it closes the drawer and moves the focus to the title. */
export function useNavigationFocus() {
  const router = useRouter();
  const focusPage = useAppNavigationFocus();
  useEffect(
    () => router.subscribe('onResolved', ({ pathChanged }) => focusPage({ pathChanged })),
    [router, focusPage],
  );
}
