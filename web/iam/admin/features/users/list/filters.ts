import { signsIn } from '../status';
import type { User } from '../read-model';

const statuses = {
  all: () => true,
  locked: (user: User) => user.status === 'locked',
  noMfa: (user: User) => signsIn(user) && !user.mfa,
  invited: (user: User) => user.status === 'invited',
  reset: (user: User) => user.status === 'reset',
  inactive: (user: User) => user.status === 'inactive',
};

export type StatusFilter = keyof typeof statuses;

export interface UserFilters {
  query: string;
  status: StatusFilter;
}

export const noFilters: UserFilters = { query: '', status: 'all' };

export const statusFilters = Object.keys(statuses) as StatusFilter[];

export const withStatus = (users: User[], status: StatusFilter) => users.filter(statuses[status]);

/** A part of the name or of the e-mail is enough. */
export function filterUsers(users: User[], { query, status }: UserFilters) {
  const wanted = query.trim().toLocaleLowerCase();

  return withStatus(users, status).filter(({ email, name }) =>
    [name, email].some((text) => text.toLocaleLowerCase().includes(wanted)),
  );
}
