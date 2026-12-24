import { may } from '../../shared/rights';
import { changeAccount } from './api';
import type { User } from './data';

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

/** Without a password there is no session either, only a link that the user has not used yet. */
export const needsPassword = ({ status }: User) => status === 'invited' || status === 'reset';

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
