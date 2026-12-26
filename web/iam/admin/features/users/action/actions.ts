import { may } from '../../../shared/rights';
import type { changeAccount } from '../api';
import { needsPassword } from '../status';
import type { User } from '../read-model';

export type UserAction = Parameters<typeof changeAccount>[0];

/** What the signed-in user may do and what makes sense for this user now. An invitation is a password reset that the user has not answered yet. */
export function actionsFor(user: User): UserAction[] {
  if (!may('manageUsers')) {
    return [];
  }
  if (user.status === 'inactive') {
    return ['reactivate', 'delete'];
  }

  return [
    'reset-password',
    ...(user.mfa ? (['reset-mfa'] as const) : []),
    ...(needsPassword(user) ? [] : (['revoke-sessions'] as const)),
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
      : user.status === 'reset'
        ? 'resend'
        : user.status === 'locked'
          ? 'unlock'
          : action;
