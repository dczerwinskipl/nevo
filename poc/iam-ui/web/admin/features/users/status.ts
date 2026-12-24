import type { StatusTone } from '@nevo/ui';

import { may } from '../../shared/rights';
import type { Status, User } from './data';

export const statusTone: Record<Status, StatusTone> = {
  active: 'success',
  locked: 'attention',
  invited: 'info',
  reset: 'info',
  inactive: 'neutral',
};

/** Only people who sign in: an invitation or an inactive account has nothing to protect yet. */
export const signsIn = ({ status }: User) => status !== 'invited' && status !== 'inactive';

export const filters = {
  all: () => true,
  locked: (user: User) => user.status === 'locked',
  noMfa: (user: User) => signsIn(user) && !user.mfa,
  invited: (user: User) => user.status === 'invited',
  reset: (user: User) => user.status === 'reset',
  inactive: (user: User) => user.status === 'inactive',
};

export type Filter = keyof typeof filters;

/** Who has no password is known from the events only. */
export const usableFilters = () =>
  (Object.keys(filters) as Filter[]).filter((key) => may('events') || (key !== 'invited' && key !== 'reset'));
