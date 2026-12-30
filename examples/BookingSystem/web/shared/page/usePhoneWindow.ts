import { useMediaQuery } from './useMediaQuery';

/** The width from which `AppWorkspace` of Nevo UI puts a panel beside the list. */
const PHONE = '(max-width: 729.98px)';

/**
 * Whether a list has its phone form. The `mode` of `useWorkspaceLayout` cannot say it: without a panel it stays
 * `stacked` up to 839 px, so a list would change its form when a panel opens.
 */
export const usePhoneWindow = () => useMediaQuery(PHONE);
