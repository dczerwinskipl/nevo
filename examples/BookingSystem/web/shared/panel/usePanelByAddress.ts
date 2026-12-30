import { useSecondaryNavigation } from '@nevo/ui';
import { useRouter } from '@tanstack/react-router';
import { useEffect, useRef, useState, type RefObject } from 'react';

import { searchWithout, type LeftStep, type PanelFlow, type PanelTarget } from './panel';

/** Opens and closes the panel of Nevo UI as the address asks. */
export function usePanelByAddress(target: PanelTarget | null): PanelFlow {
  const { open, close, isOpen } = useSecondaryNavigation();
  const leaving = useRef(false);
  const asked = useRef<string>(undefined);
  const key = target?.params.key;

  useEffect(() => {
    asked.current = key;
    if (!target) {
      void close();
      return;
    }
    void open(target.definition, target.params).then(() => {
      // The list was left, or the address was, before the panel was there.
      if (asked.current === undefined) {
        void close();
      }
    });
  }, [key]);
  // Leaving the list takes the panel with it.
  useEffect(
    () => () => {
      asked.current = undefined;
      void close();
    },
    [],
  );

  return {
    target,
    leaving,
    leave: useFollowingAddress(isOpen, leaving),
  };
}

/**
 * The address after the arrow or the cross. Only after Nevo UI has moved is it known which of the two it was: this is
 * rendered together with that move, and a panel that is still open went one step back.
 */
function useFollowingAddress(isOpen: boolean, leaving: RefObject<boolean>) {
  const router = useRouter();
  const [left, setLeft] = useState<LeftStep>();
  useEffect(() => {
    if (!left) {
      return;
    }
    const { params, former } = left;
    const back = former !== undefined && isOpen;
    void router
      .navigate({
        to: back ? former : params.list,
        search: ((search: object) => (back ? search : searchWithout(search, params.ownSearch))) as never,
        resetScroll: false,
      })
      .finally(() => (leaving.current = false));
  }, [left]);

  return (from: LeftStep) => {
    leaving.current = true;
    // Nevo UI asks first and moves a few microtasks later. A new task comes after that, so the render with this state
    // has the move in it.
    setTimeout(() => setLeft({ ...from }));
  };
}
