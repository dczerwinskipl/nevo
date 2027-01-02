import { useMediaQuery } from './useMediaQuery';

/** The width below which `AppShell` of Nevo UI closes the navigation. It does not tell this to a page. */
const DRAWER = '(max-width: 1107.98px)';

export const useNavigationInDrawer = () => useMediaQuery(DRAWER);
