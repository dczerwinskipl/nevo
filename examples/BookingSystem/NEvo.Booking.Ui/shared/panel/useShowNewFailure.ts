import { useEffect, type RefObject } from 'react';

import { useFailures } from './failures';

/** What a user does before a scroll of their own. */
const BY_THE_USER = ['pointerdown', 'touchstart', 'wheel', 'keydown'] as const;

/** How long the way back to a list can still move it. */
const SETTLING = 500;

/**
 * Takes the list back to its top for a new failure, once for each. Only what is around the messages scrolls, so a panel
 * keeps its place. A phone covers the list with the open panel; the list goes to its top when the user has it again. While
 * the panel arrives, the list is still drawn under it but is not the active surface of Nevo UI, so that does not count.
 *
 * The way back to a covered list moves it again: the router puts the former position back and Nevo UI gives the focus to
 * the row that opened the panel. So the list stays at its top for a moment, until the user does something.
 */
export function useShowNewFailure(messages: RefObject<HTMLElement | null>) {
  const { told, unseen } = useFailures();
  const newest = told[0]?.id;

  useEffect(() => {
    const element = messages.current;
    if (!element) {
      return;
    }
    const toTop = () => {
      for (let around = element.parentElement; around; around = around.parentElement) {
        around.scrollTop = 0;
      }
    };
    const release = () => {
      clearTimeout(held);
      document.removeEventListener('scroll', toTop, true);
      BY_THE_USER.forEach((type) => document.removeEventListener(type, release, true));
    };
    let held: ReturnType<typeof setTimeout> | undefined;
    const hold = () => {
      document.addEventListener('scroll', toTop, true);
      BY_THE_USER.forEach((type) => document.addEventListener(type, release, true));
      held = setTimeout(release, SETTLING);
    };
    let covered = false;
    const show = () => {
      if (!unseen.current) {
        return;
      }
      if (!element.getClientRects().length || element.closest('[data-workspace-active="false"]')) {
        covered = true;
        return;
      }
      unseen.current = false;
      toTop();
      if (covered) {
        hold();
      }
    };
    // At once: a panel can be closed before the first frame after the answer.
    show();
    // It tells when a hidden list is drawn.
    const size = new ResizeObserver(show);
    size.observe(element);
    // A panel closed before it has arrived leaves the list drawn as it was; only the surface becomes active.
    const active = new MutationObserver(show);
    const surface = element.closest('[data-workspace-active]');
    if (surface) {
      active.observe(surface, { attributeFilter: ['data-workspace-active'] });
    }

    return () => {
      size.disconnect();
      active.disconnect();
      release();
    };
  }, [newest]);
}
