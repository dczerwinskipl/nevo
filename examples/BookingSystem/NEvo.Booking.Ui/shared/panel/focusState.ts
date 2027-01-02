/** The focus to the state the panel of this element shows, or to its heading when it shows none. */
export function focusState(within: HTMLElement) {
  const panel = within.closest('[data-panel]');
  const target =
    panel?.querySelector<HTMLElement>('[data-panel-state]') ??
    within.closest('[data-workspace-surface]')?.querySelector<HTMLElement>('[data-workspace-header-title]');
  if (target) {
    target.tabIndex = -1;
    target.focus();
  }
}
