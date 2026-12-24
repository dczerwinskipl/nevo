import type { StatusTone } from '@nevo/ui';

import type { Status, User } from './read-model';

export const statusTone: Record<Status, StatusTone> = {
  active: 'success',
  locked: 'attention',
  invited: 'info',
  reset: 'info',
  inactive: 'neutral',
};

/** Only people who sign in: an invitation or an inactive account has nothing to protect yet. */
export const signsIn = ({ status }: User) => status !== 'invited' && status !== 'inactive';

/** Without a password there is no session either, only a link that the user has not used yet. */
export const needsPassword = ({ status }: User) => status === 'invited' || status === 'reset';
