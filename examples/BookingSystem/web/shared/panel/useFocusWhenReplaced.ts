import { useEffect, useRef } from 'react';

import { focusState } from './focusState';

/**
 * For what takes the place of a form: what had the focus has gone with the form, so the panel takes it. `replacesForm`
 * is false for a panel that opened this way. The ref goes on an element inside the panel.
 */
export function useFocusWhenReplaced(replacesForm: boolean) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const lost = !document.activeElement || document.activeElement === document.body;
    if (replacesForm && lost && ref.current) {
      focusState(ref.current);
    }
  }, [replacesForm]);

  return ref;
}
