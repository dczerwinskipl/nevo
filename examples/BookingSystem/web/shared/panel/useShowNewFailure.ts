import { useEffect, type RefObject } from 'react';

import { useFailures } from './failures';

/**
 * Takes the list back to its top for a new failure, once for each. Only what is around the messages scrolls, so a panel
 * keeps its place. A phone covers the list with the open panel; the list goes to its top when it is on the screen again,
 * also over a position that was just put back.
 */
export function useShowNewFailure(messages: RefObject<HTMLElement | null>) {
  const { told, unseen } = useFailures();
  const newest = told[0]?.id;

  useEffect(() => {
    const element = messages.current;
    if (!element) {
      return;
    }
    // It tells the size at once, and again when a hidden list is shown.
    const observer = new ResizeObserver(() => {
      if (!unseen.current || !element.getClientRects().length) {
        return;
      }
      unseen.current = false;
      for (let around = element.parentElement; around; around = around.parentElement) {
        around.scrollTop = 0;
      }
    });
    observer.observe(element);

    return () => observer.disconnect();
  }, [newest]);
}
