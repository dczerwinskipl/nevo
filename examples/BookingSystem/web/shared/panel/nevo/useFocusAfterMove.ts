import { useEffect, useRef } from 'react';

import type { PanelTarget } from '../panel';

const focused = () => (document.activeElement === document.body ? null : document.activeElement);

/**
 * Nevo UI gives the focus back to what opened a panel or a step. A panel or a step that was opened by its address has no
 * such button: then the heading of the step, or after closing the row or the heading of the list, takes the focus.
 */
export function useFocusAfterMove(target: PanelTarget | null) {
  const last = useRef<{ id?: string; where: string }>(undefined);
  const where = target ? `${target.params.key} ${target.step}` : '';
  useEffect(() => {
    const was = last.current;
    last.current = { id: target?.params.id, where };
    if (!was || was.where === where || (!where && !was.where)) {
      return;
    }
    // After Nevo UI has tried it itself.
    const timer = setTimeout(() => {
      if (focused()) {
        return;
      }
      const row =
        !where && was.id !== undefined
          ? document.querySelector<HTMLElement>(`[data-focus-key="${CSS.escape(was.id)}"] button`)
          : null;
      const heading = document.querySelector<HTMLElement>(
        where
          ? '[data-workspace-surface="secondary"]:not([inert]) [data-workspace-header-title]'
          : '[data-workspace-active="true"] h1',
      );
      if (!row && heading) {
        heading.tabIndex = -1;
      }
      (row ?? heading)?.focus({ preventScroll: true });
    }, 100);

    return () => clearTimeout(timer);
    // `where` says everything of the target that moves the focus.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [where]);
}
