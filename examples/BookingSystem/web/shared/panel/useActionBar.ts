import { useEffect, useLayoutEffect, useRef, useState, type MouseEvent, type RefObject } from 'react';

import { useSlow } from '../useSlow';
import { HELD_BACK, repeatsPlace } from './presses';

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

const panelOf = (element: Element | null) => element?.closest('[data-panel]') ?? undefined;

/** Whether the focus is still in the bar, or nowhere since what had it has gone. */
const hasFocus = (bar: HTMLElement) =>
  !document.activeElement || document.activeElement === document.body || bar.contains(document.activeElement);

/**
 * The action whose button the user pressed, until it goes: also after its answer, because the new state is often read
 * later. It is forgotten as soon as the user presses or focuses something outside the bar.
 */
function usePressed(bar: RefObject<HTMLElement | null>) {
  const pressed = useRef<string>(undefined);
  useEffect(() => {
    const leave = (event: Event) => {
      if (!bar.current?.contains(event.target as Node)) {
        pressed.current = undefined;
      }
    };
    document.addEventListener('pointerdown', leave, true);
    document.addEventListener('focusin', leave, true);

    return () => {
      document.removeEventListener('pointerdown', leave, true);
      document.removeEventListener('focusin', leave, true);
    };
  }, [bar]);

  return pressed;
}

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
  actions: readonly { id: string; label: string; disabled?: boolean; question?: { about?: string } }[];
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
  const pressed = usePressed(bar);
  const returnTo = useRef<string>(undefined);
  const wasBusy = useRef(busy);
  const askedAbout = useRef<string>(undefined);
  const aboutOf = (id: string) => actions.find((action) => action.id === id)?.question?.about;
  const abouts = actions.map((action) => action.question?.about).join('|');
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
    // A button that cannot be used has lost the focus, and there is nothing left to ask about it.
    const has = (id: string) => actions.some((action) => action.id === id && !action.disabled);
    // A question ends with an answer without a failure, and for good with its action or what it was asked about.
    if (asked !== undefined && (!has(asked) || askedAbout.current !== aboutOf(asked) || (answered && !failed))) {
      // The button that opened it takes the focus of the final one, and passes it on when it goes.
      if (has(asked) && pressed.current === asked && bar.current && hasFocus(bar.current)) {
        returnTo.current = asked;
      }
      setAsked(undefined);
    }
    const id = pressed.current;
    if (id === undefined || busy !== undefined || has(id)) {
      return;
    }
    pressed.current = undefined;
    // Not when the user has gone somewhere else meanwhile, also not to another button of the bar.
    const onAnother = actions.some(
      (action) => action.id !== id && !action.disabled && buttons.current.get(action.id) === document.activeElement,
    );
    if (bar.current && hasFocus(bar.current) && !onAnother) {
      focusState(bar.current);
    }
  }, [names, busy, failed, abouts]);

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
    ask: (id: string) => {
      // The focus goes into the question: if its action goes meanwhile, it is the bar that sends it on.
      pressed.current = id;
      askedAbout.current = aboutOf(id);
      setAsked(id);
    },
    keep: () => {
      pressed.current = undefined;
      returnTo.current = asking;
      setAsked(undefined);
    },
    press: (id: string) => {
      pressed.current = id;
    },
  };
}
