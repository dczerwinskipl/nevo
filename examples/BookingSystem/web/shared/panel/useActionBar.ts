import { useEffect, useLayoutEffect, useRef, useState, type MouseEvent, type RefObject } from 'react';

import { useSlow } from '../useSlow';
import { HELD_BACK, repeatsPlace } from './presses';

/**
 * Holds back the second click of a double click: one in the same place as the click before it, while the buttons have
 * changed less than 0.7 seconds ago. `meaning` is everything that gives a button its place and its meaning.
 */
function useDoubleClickGuard(meaning: string) {
  const changedAtRef = useRef(0);
  useLayoutEffect(() => {
    changedAtRef.current = Date.now();
  }, [meaning]);

  return (event: MouseEvent) => {
    if (repeatsPlace() && Date.now() - changedAtRef.current < HELD_BACK) {
      changedAtRef.current = Date.now();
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
function usePressed(barRef: RefObject<HTMLElement | null>) {
  const pressedRef = useRef<string>(undefined);
  useEffect(() => {
    const leave = (event: Event) => {
      if (!barRef.current?.contains(event.target as Node)) {
        pressedRef.current = undefined;
      }
    };
    document.addEventListener('pointerdown', leave, true);
    document.addEventListener('focusin', leave, true);

    return () => {
      document.removeEventListener('pointerdown', leave, true);
      document.removeEventListener('focusin', leave, true);
    };
  }, [barRef]);

  return pressedRef;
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

type Action = { id: string; label: string; disabled?: boolean; question?: { about?: string } };

const aboutOf = (actions: readonly Action[], id: string) => actions.find((action) => action.id === id)?.question?.about;

/** The question of a bar and where the focus goes: what the user pressed, what took its place, what is left. */
export function useActionBar({
  actions,
  busy,
  failed,
  state,
}: {
  actions: readonly Action[];
  busy?: string;
  /** The action whose message is shown. */
  failed?: string;
  /** Changes when the thing of the panel has another state, also with the same actions. */
  state?: string;
}) {
  const [asked, setAsked] = useState<string>();
  const asking = actions.find((action) => action.id === asked)?.id;
  const barRef = useRef<HTMLDivElement>(null);
  const buttonsRef = useRef(new Map<string, HTMLButtonElement>());
  const safeRef = useRef<HTMLButtonElement>(null);
  const pressedRef = usePressed(barRef);
  const returnToRef = useRef<string>(undefined);
  const wasBusyRef = useRef(busy);
  const askedAboutRef = useRef<string>(undefined);
  const names = actions.map((action) => `${action.id}:${action.label}:${action.disabled ?? false}`).join('|');
  const onClickCapture = useDoubleClickGuard([asking, names, busy, failed, state].join(' '));
  const slow = useSlow(busy !== undefined);

  useEffect(() => {
    if (asking) {
      safeRef.current?.focus();
    } else if (returnToRef.current) {
      buttonsRef.current.get(returnToRef.current)?.focus();
      returnToRef.current = undefined;
    }
  }, [asking]);

  // `actions` is new with every rendering, so this runs after each one; every step in it happens once.
  useEffect(() => {
    const answered = wasBusyRef.current !== undefined && busy === undefined;
    wasBusyRef.current = busy;
    // A button that cannot be used has lost the focus, and there is nothing left to ask about it.
    const has = (id: string) => actions.some((action) => action.id === id && !action.disabled);
    // A question ends with an answer without a failure, and for good with its action or what it was asked about.
    if (asked !== undefined && (!has(asked) || askedAboutRef.current !== aboutOf(actions, asked) || (answered && !failed))) {
      // The button that opened it takes the focus of the final one, and passes it on when it goes.
      if (has(asked) && pressedRef.current === asked && barRef.current && hasFocus(barRef.current)) {
        returnToRef.current = asked;
      }
      setAsked(undefined);
    }
    const id = pressedRef.current;
    if (id === undefined || busy !== undefined || has(id)) {
      return;
    }
    pressedRef.current = undefined;
    // Not when the user has gone somewhere else meanwhile, also not to another button of the bar.
    const onAnother = actions.some(
      (action) => action.id !== id && !action.disabled && buttonsRef.current.get(action.id) === document.activeElement,
    );
    if (barRef.current && hasFocus(barRef.current) && !onAnother) {
      focusState(barRef.current);
    }
  }, [actions, asked, busy, failed, pressedRef]);

  return {
    asking,
    slow,
    barRef,
    safeRef,
    onClickCapture,
    button: (id: string) => (element: HTMLButtonElement | null) => {
      if (element) {
        buttonsRef.current.set(id, element);
      }
    },
    ask: (id: string) => {
      // The focus goes into the question: if its action goes meanwhile, it is the bar that sends it on.
      pressedRef.current = id;
      askedAboutRef.current = aboutOf(actions, id);
      setAsked(id);
    },
    keep: () => {
      pressedRef.current = undefined;
      returnToRef.current = asking;
      setAsked(undefined);
    },
    press: (id: string) => {
      pressedRef.current = id;
    },
  };
}
