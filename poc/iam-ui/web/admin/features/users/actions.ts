import { changeAccount } from './api';
import type { User } from './data';

export type UserAction = Parameters<typeof changeAccount>[0];

/** What makes sense for this user now. An invitation is a password reset that the user has not answered yet. */
export function actionsFor(user: User): UserAction[] {
  if (user.status === 'inactive') {
    return ['reactivate', 'delete'];
  }

  return [
    'reset-password',
    ...(user.mfa ? (['reset-mfa'] as const) : []),
    ...(user.status === 'invited' ? [] : (['revoke-sessions'] as const)),
    'deactivate',
    'delete',
  ];
}

/** The texts of an action: `action.<key>` is its name, `confirm.<key>` its question. */
export const actionKey = (action: UserAction, user: User) =>
  action !== 'reset-password'
    ? action
    : user.status === 'invited'
      ? 'invite'
      : user.status === 'locked'
        ? 'unlock'
        : action;
