import { useSyncExternalStore } from 'react';

/** The width below which `AppShell` of Nevo UI closes the navigation. It does not tell this to a page. */
const DRAWER = '(max-width: 1107.98px)';

const subscribe = (changed: () => void) => {
  const query = matchMedia(DRAWER);
  query.addEventListener('change', changed);

  return () => query.removeEventListener('change', changed);
};

export const useNavigationInDrawer = () => useSyncExternalStore(subscribe, () => matchMedia(DRAWER).matches);
