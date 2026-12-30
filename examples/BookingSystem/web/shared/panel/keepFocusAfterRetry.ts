let stop: (() => void) | undefined;

/** What takes the focus in the panel: "Try again" when the reading failed, then the state, then the heading. */
const TARGETS = ['[data-retry]', '[data-panel-state]', '[data-workspace-header-title]'];

const targetIn = (surface: Element) => {
  for (const selector of TARGETS) {
    const found = [...surface.querySelectorAll<HTMLElement>(selector)].find((one) => !one.closest('[inert]'));
    if (found) {
      return found;
    }
  }

  return undefined;
};

/**
 * Keeps the focus in the panel while what "Try again" reads takes the place of what was there. It follows the content of
 * the panel and not one component, because the button and what comes after it belong to different ones. It ends when the
 * state has the focus, or when the user goes somewhere else.
 */
export function keepFocusAfterRetry(button: HTMLElement) {
  stop?.();
  const surface = button.closest('[data-workspace-surface]');
  if (!surface) {
    return;
  }
  const { pathname } = window.location;
  let own: Element = button;

  const follow = new MutationObserver(() => {
    const { activeElement } = document;
    if (!surface.isConnected || window.location.pathname !== pathname) {
      end();

      return;
    }
    const target = targetIn(surface);
    if (!target || (activeElement && activeElement !== document.body && activeElement !== own)) {
      return;
    }
    if (target !== activeElement) {
      own = target;
      if (!target.matches('[data-retry]')) {
        target.tabIndex = -1;
      }
      target.focus({ preventScroll: true });
    }
    if (target.matches('[data-panel-state]')) {
      end();
    }
  });
  const leave = (event: Event) => {
    if (event.target !== own) {
      end();
    }
  };
  const press = (event: Event) => {
    if (!own.contains(event.target as Node)) {
      end();
    }
  };
  function end() {
    follow.disconnect();
    document.removeEventListener('focusin', leave, true);
    document.removeEventListener('pointerdown', press, true);
    stop = undefined;
  }

  follow.observe(surface, { childList: true, subtree: true });
  document.addEventListener('focusin', leave, true);
  document.addEventListener('pointerdown', press, true);
  stop = end;
}
