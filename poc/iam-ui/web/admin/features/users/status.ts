import type { StatusTone } from '@nevo/ui';

import type { Status, User } from './data';

export const statusTone: Record<Status, StatusTone> = {
  active: 'success',
  locked: 'attention',
  invited: 'info',
  inactive: 'neutral',
};

/** Only people who sign in: an invitation or an inactive account has nothing to protect yet. */
export const signsIn = ({ status }: User) => status === 'active' || status === 'locked';

export const filters = {
  all: () => true,
  locked: (user: User) => user.status === 'locked',
  noMfa: (user: User) => signsIn(user) && !user.mfa,
  invited: (user: User) => user.status === 'invited',
  inactive: (user: User) => user.status === 'inactive',
};

export type Filter = keyof typeof filters;
