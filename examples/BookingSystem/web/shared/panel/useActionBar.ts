import { useEffect, useLayoutEffect, useRef, useState, type MouseEvent } from 'react';

import { HELD_BACK, repeatsPlace } from './presses';

/** How long an action may take before the bar says that it is slow. */
const SLOW = 2000;

/**
 * Holds back the second click of a double click: one in the same place as the click before it, while the buttons have
 * changed less than 0.7 seconds ago. `meaning` is everything that gives a button its place and its meaning.
 */
function useDoubleClickGuard(meaning: string) {
  const changedAt = useRef(0);
  useLayoutEffect(() => {
    changedAt.current = Date.now();
  }, [meaning]);

  return (event: MouseEvent) => {
    if (repeatsPlace() && Date.now() - changedAt.current < HELD_BACK) {
      changedAt.current = Date.now();
      event.preventDefault();
      event.stopPropagation();
    }
  };
}

function useSlow(busy: boolean) {
  const [slow, setSlow] = useState(false);
  useEffect(() => {
    if (!busy) {
      return;
    }
    const timer = setTimeout(() => setSlow(true), SLOW);

    return () => {
      clearTimeout(timer);
      setSlow(false);
    };
  }, [busy]);

  return slow;
}

const panelOf = (element: Element | null) => element?.closest('[data-panel]') ?? undefined;

/** The state the panel shows, or its heading when it shows none. */
function focusState(bar: HTMLElement) {
  const panel = panelOf(bar);
  const target =
    panel?.querySelector<HTMLElement>('[data-panel-state]') ??
    bar.closest('[data-workspace-surface]')?.querySelector<HTMLElement>('[data-workspace-header-title]');
  if (target) {
    target.tabIndex = -1;
    target.focus();
  }
}

/** The question of a bar and where the focus goes: what the user pressed, what took its place, what is left. */
export function useActionBar({
  actions,
  busy,
  failed,
  state,
}: {
  actions: readonly { id: string; label: string; disabled?: boolean }[];
  busy?: string;
  /** The action whose message is shown. */
  failed?: string;
  /** Changes when the thing of the panel has another state, also with the same actions. */
  state?: string;
}) {
  const [asked, setAsked] = useState<string>();
  const asking = actions.find((action) => action.id === asked)?.id;
  const bar = useRef<HTMLDivElement>(null);
  const buttons = useRef(new Map<string, HTMLButtonElement>());
  const safe = useRef<HTMLButtonElement>(null);
  const pressed = useRef<string>(undefined);
  const returnTo = useRef<string>(undefined);
  const wasBusy = useRef(busy);
  const names = actions.map((action) => `${action.id}:${action.label}:${action.disabled ?? false}`).join('|');
  const onClickCapture = useDoubleClickGuard([asking, names, busy, failed, state].join(' '));
  const slow = useSlow(busy !== undefined);

  useEffect(() => {
    if (asking) {
      safe.current?.focus();
    } else if (returnTo.current) {
      buttons.current.get(returnTo.current)?.focus();
      returnTo.current = undefined;
    }
  }, [asking]);

  useEffect(() => {
    const answered = wasBusy.current !== undefined && busy === undefined;
    wasBusy.current = busy;
    // An answer without a failure ends the question.
    if (answered && !failed) {
      setAsked(undefined);
    }
    const id = pressed.current;
    if (id === undefined || busy !== undefined) {
      return;
    }
    if (!actions.some((action) => action.id === id)) {
      pressed.current = undefined;
      // Not when the user has gone somewhere else meanwhile.
      const focused = document.activeElement;
      if (bar.current && (!focused || focused === document.body || bar.current.contains(focused))) {
        focusState(bar.current);
      }
    } else if (answered) {
      pressed.current = undefined;
    }
  }, [names, busy, failed]);

  return {
    asking,
    slow,
    bar,
    safe,
    onClickCapture,
    button: (id: string) => (element: HTMLButtonElement | null) => {
      if (element) {
        buttons.current.set(id, element);
      }
    },
    ask: (id: string) => setAsked(id),
    keep: () => {
      returnTo.current = asking;
      setAsked(undefined);
    },
    press: (id: string) => {
      pressed.current = id;
    },
  };
}
