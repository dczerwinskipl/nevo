import { useAppNavigationFocus } from '@nevo/ui';
import { useRouter } from '@tanstack/react-router';
import { useEffect } from 'react';

/** The heading of the page in front. The shell looks for it the same way. */
const HEADING = '[data-workspace-active="true"] h1';

function focusHeading() {
  const heading = document.querySelector<HTMLElement>(HEADING);
  if (heading) {
    heading.tabIndex = -1;
    heading.focus({ preventScroll: true });
  }
}

/**
 * After a change of page the focus goes to its heading. The shell moves it only while the drawer of a narrow window is
 * open, and then also closes the drawer. Use this in a part of the shell that is there at every width; the navigation is
 * not.
 */
export function useNavigationFocus() {
  const router = useRouter();
  const focusPage = useAppNavigationFocus();
  useEffect(
    () =>
      router.subscribe('onRendered', ({ fromLocation, pathChanged }) => {
        focusPage({ pathChanged });
        if (fromLocation && pathChanged) {
          // Once the page has drawn its header.
          requestAnimationFrame(focusHeading);
        }
      }),
    [router, focusPage],
  );
}
