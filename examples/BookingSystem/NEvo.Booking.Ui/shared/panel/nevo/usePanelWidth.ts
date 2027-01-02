import { useState, useSyncExternalStore } from 'react';

import { useNavigationInDrawer } from '../../page/useNavigationInDrawer';

/** The width of a panel as the mockup has it, in px. Nevo UI's own is narrower. */
const WIDTH = 400;

/** What the open navigation of `AppShell` takes from the window. It does not tell this to a page. */
const NAVIGATION = 268;

/** What the user has chosen, kept for every place while the application is open. */
let chosen: number | undefined;

const subscribe = (changed: () => void) => {
  addEventListener('resize', changed);

  return () => removeEventListener('resize', changed);
};

/** The share of the page that the panel takes: about 400 px until the user moves the splitter. */
export function usePanelWidth() {
  const window_ = useSyncExternalStore(subscribe, () => innerWidth);
  const inDrawer = useNavigationInDrawer();
  const [ratio, setRatio] = useState(chosen);

  return {
    secondaryRatio: ratio ?? Math.min(0.5, WIDTH / (window_ - (inDrawer ? 0 : NAVIGATION))),
    onSecondaryRatioChange: (next: number, mode: 'auto' | 'manual') => {
      if (mode === 'manual') {
        chosen = next;
        setRatio(next);
      }
    },
  };
}
