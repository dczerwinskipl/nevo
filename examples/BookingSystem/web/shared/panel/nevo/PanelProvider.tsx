import { AppWorkspaceProvider, useSecondaryNavigation } from '@nevo/ui';
import { useRouter } from '@tanstack/react-router';
import { useCallback, useContext, useEffect, useRef, useState, type ReactNode } from 'react';

import { stepStore } from '../../step/steps';
import { searchWithout, type LeftStep, type PanelTarget } from '../panel';
import { PanelFlowContext, PanelTargetContext } from './model';
import { stackOf } from './stackOf';

/** The panels of the application. It stands above the pages: one owner, which knows only the present address. */
export function PanelProvider({ children }: { children: ReactNode }) {
  return (
    <AppWorkspaceProvider>
      <PanelOwner>{children}</PanelOwner>
    </AppWorkspaceProvider>
  );
}

interface Asked {
  owner: object;
  target: PanelTarget | null;
}

/** Opens and closes the panel of Nevo UI as the address asks. */
function PanelOwner({ children }: { children: ReactNode }) {
  const { open, close, isOpen } = useSecondaryNavigation();
  const [asked, setAsked] = useState<Asked>();
  const ask = useCallback((owner: object, target: PanelTarget | null) => {
    setAsked({ owner, target });

    // The next page has often asked already when the former one goes: then its question stays.
    return () => setAsked((present) => (present?.owner === owner ? undefined : present));
  }, []);
  const target = asked?.target ?? null;
  const key = target?.params.key;
  const present = useRef(key);

  useEffect(() => {
    present.current = key;
    if (!target) {
      void close();
      return;
    }
    void open(target.definition, target.params).then(() => {
      // The list was left, or the address was, before the panel was there.
      if (present.current === undefined) {
        void close();
      }
    });
    // Another panel is another key; `open` and `close` are new with every rendering.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);

  // What the address no longer asks for was left, and its entry goes. While no page says what is asked for, as during a
  // loading, nothing was left.
  const stack = asked ? stackOf(target).join(' ') : undefined;
  useEffect(() => {
    if (stack !== undefined) {
      stepStore().open(stack.split(' ').filter(Boolean));
    }
  }, [stack]);

  const { leaving, leave } = useFollowingAddress(isOpen);

  return (
    <PanelTargetContext value={ask}>
      <PanelFlowContext value={{ target, leaving, leave }}>{children}</PanelFlowContext>
    </PanelTargetContext>
  );
}

/** For a page: says which panel and step its address asks for. */
export function usePanelTarget(target: PanelTarget | null) {
  const ask = useContext(PanelTargetContext);
  const [owner] = useState(() => ({}));
  const latest = useRef(target);
  useEffect(() => {
    latest.current = target;
  });
  const key = target?.params.key;
  const step = target?.step;

  useEffect(() => ask?.(owner, latest.current), [ask, owner, key, step]);
}

/**
 * The address after the arrow or the cross. Only after Nevo UI has moved is it known which of the two it was: this is
 * rendered together with that move, and a panel that is still open went one step back.
 */
function useFollowingAddress(isOpen: boolean) {
  const leaving = useRef(false);
  const router = useRouter();
  const [left, setLeft] = useState<LeftStep>();
  const opened = useRef(isOpen);
  useEffect(() => {
    opened.current = isOpen;
  });
  useEffect(() => {
    if (!left) {
      return;
    }
    const { params, former } = left;
    const back = former !== undefined && opened.current;
    const to: string = back ? former : params.list;
    void router
      .navigate({
        to,
        search: (search: object) => (back ? search : searchWithout(search, params.ownSearch)),
        resetScroll: false,
      })
      .finally(() => (leaving.current = false));
  }, [left, router]);

  const leave = (from: LeftStep) => {
    leaving.current = true;
    // Nevo UI asks first and moves a few microtasks later. A new task comes after that, so the render with this state
    // has the move in it.
    setTimeout(() => setLeft({ ...from }));
  };

  return { leaving, leave };
}
