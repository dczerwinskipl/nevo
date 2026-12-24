import type { User } from '../../users/read-model';
import type { Access, Assignment } from './api';
import { type Held, heldRoles } from './held';

export interface Holder extends Held<Assignment> {
  user: User;
}

/** The users with a role. A person who got it twice is there once. */
export const holdersOf = (
  roleId: string,
  users: readonly User[],
  access: ReadonlyMap<string, Pick<Access, 'assignments'>>,
): Holder[] =>
  users.flatMap((user) =>
    heldRoles(access.get(user.id)?.assignments.filter((item) => item.roleId === roleId) ?? []).map(
      (held) => ({ ...held, user }),
    ),
  );
