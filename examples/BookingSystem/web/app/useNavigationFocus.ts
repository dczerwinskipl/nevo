import { useAppNavigationFocus } from '@nevo/ui';
import { useRouter } from '@tanstack/react-router';
import { useEffect, useRef } from 'react';

import { placeAt } from './paths';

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
      router.subscribe('onRendered', ({ fromLocation, toLocation, pathChanged }) => {
        focusPage({ pathChanged });
        // A panel that opens or closes over the same list moves the focus itself.
        const place = (pathname: string) => placeAt(pathname) ?? pathname;
        if (fromLocation && place(fromLocation.pathname) !== place(toLocation.pathname)) {
          // Once the page has drawn its header.
          requestAnimationFrame(focusHeading);
        }
      }),
    [router, focusPage],
  );
}

/** What is in front besides the address. */
export interface View {
  hotelId?: string;
  /** Which page or places are shown, and whether a part of them is missing. */
  screen: string;
  /** An open panel changed the hotel; the focus is its own. */
  byPanel?: boolean;
}

/**
 * The same for a change of view that leaves the address as it was. Another hotel takes the focus to the heading; a picker
 * that stays on the screen, as in a wide window, takes it back to where the user was. Other changes move it only when
 * the focused element went with the old view, as a "Try again" does that worked.
 */
export function useViewFocus(view: View | undefined) {
  const focusPage = useAppNavigationFocus();
  const last = useRef<View>(undefined);
  const hotelId = view?.hotelId;
  const screen = view?.screen;
  const byPanel = view?.byPanel;
  useEffect(() => {
    // Without a screen nothing is decided yet.
    if (screen === undefined) {
      return;
    }
    const was = last.current;
    last.current = { hotelId, screen };
    if (!was) {
      return;
    }
    if (was.hotelId !== hotelId && !byPanel) {
      // Also closes the drawer, which the hotel was chosen in.
      focusPage({ pathChanged: true });
      requestAnimationFrame(focusHeading);
    } else if (was.screen !== screen) {
      requestAnimationFrame(() => {
        if (document.activeElement === document.body) {
          focusHeading();
        }
      });
    }
  }, [hotelId, screen, focusPage]);
}
